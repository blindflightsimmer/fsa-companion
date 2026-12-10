using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;
using Microsoft.FlightSimulator.SimConnect;
using static Microsoft.FlightSimulator.SimConnect.SimConnect;

namespace FsaCompanion.Sim;

/// <summary>
/// FSA Companion's own SimConnect link. It does two things: the penalty guard's 1 Hz frame (started only while the
/// FS Airlines client runs) and the aircraft's ICAO type (from ATC MODEL), so the charter list starts on the
/// aircraft being flown. It connects by itself whenever Flight Simulator is running and reconnects after the sim
/// restarts. Messages arrive on a hidden window, so every event is raised on the UI thread.
/// </summary>
public sealed class SimConnectManager : IDisposable
{
    private enum Definitions { Guard = 1, AircraftInfo = 2 }
    private enum Events { PauseSet = 1 }
    private enum Requests { Guard = 1, AircraftInfo = 2 }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
    public struct FsaGuardData
    {
        public double OnGround;
        public double GroundSpeedKts;
        public double IasKts;
        public double IndicatedAltitudeFt;
        public double AglFt;
        public double ParkingBrake;
        public double SimRate;
        public double Latitude;
        public double Longitude;
        public double FuelLbs;
        public double MaxGrossWeightLbs;
        public double TotalWeightLbs;
        public double GearHandle;
        public double PressureAltitudeFt;
        // the flight recorder's (FlightRecorder): added after the guard's own fields, in the same order as OnOpen's list
        public double VerticalSpeedFpm;
        public double BankDeg;
        public double HeadingTrueDeg;
        public double FlapsPercent;
        public double GForce;
        public double PitchDeg;
        // the schedule's clock (FsaFlightClock): the simulator's own time, which runs with the sim rate and stops in a pause
        public double SimAbsoluteSeconds;
        // the ready check's: the aircraft's own empty weight, to tell a load that is off from an aircraft that weighs differently
        public double EmptyWeightLbs;
        // the fuel check's wind against the plan (FsaWindCheck): the wind where the aircraft is (true, blowing from) and its track
        public double AmbientWindDirDeg;
        public double AmbientWindKts;
        public double GroundTrackTrueDeg;
        // the debrief's night landings (LandingConditions): the simulator's own date and time, which the pilot may have
        // set to anything, so the real clock cannot say whether it was dark
        public double ZuluSeconds;
        public double ZuluDayOfYear;
        // the upset guard's (FsaUpsetGuard)
        public double StallWarning;
        // on blocks waits for the engines to be shut down (the client says "On blocks" at any stop with the brake set)
        public double Eng1Combustion;
        public double Eng2Combustion;
        public double Eng3Combustion;
        public double Eng4Combustion;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
    private struct AircraftInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AtcModel;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Title;
        public double WingSpanFt;
    }

    private const int WM_USER_SIMCONNECT = 0x0402;

    private readonly MessageWindow _window;
    private readonly System.Windows.Forms.Timer _retry = new() { Interval = 5000 };
    private Microsoft.FlightSimulator.SimConnect.SimConnect? _sc;
    private bool _guardWanted;

    public bool IsConnected { get; private set; }
    public string CurrentAircraftIcaoType { get; private set; } = "";
    public string CurrentAircraftTitle { get; private set; } = "";
    /// <summary>The loaded aircraft's WING SPAN in feet (0 until known): which stands it fits.</summary>
    public double CurrentAircraftWingspanFt { get; private set; }

    public event EventHandler<FsaGuardData>? FsaGuardDataReceived;
    /// <summary>True on connect, false on disconnect.</summary>
    public event Action<bool>? ConnectionChanged;

    public SimConnectManager()
    {
        _window = new MessageWindow(this);
        _retry.Tick += (_, _) => TryConnect();
    }

    public void Start()
    {
        TryConnect();
        _retry.Start();
    }

    public void StartFsaGuardMonitoring() { _guardWanted = true; SetGuardPeriod(SIMCONNECT_PERIOD.SECOND); }

    public void StopFsaGuardMonitoring() { _guardWanted = false; SetGuardPeriod(SIMCONNECT_PERIOD.NEVER); }

    private static bool SimRunning()
    {
        foreach (var name in new[] { "FlightSimulator2024", "FlightSimulator" })
        {
            var ps = Process.GetProcessesByName(name);
            bool any = ps.Length > 0;
            foreach (var p in ps) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    private void TryConnect()
    {
        if (IsConnected || _sc != null) return;
        if (!SimRunning()) return;
        try
        {
            _sc = new Microsoft.FlightSimulator.SimConnect.SimConnect(AppPaths.AppName, _window.Handle, WM_USER_SIMCONNECT, null, 0);
            _sc.OnRecvOpen += OnOpen;
            _sc.OnRecvQuit += (_, _) => Disconnect("the simulator closed");
            _sc.OnRecvException += (_, e) => Log.Debug("SimConnect", $"exception {(SIMCONNECT_EXCEPTION)e.dwException} (send {e.dwSendID})");
            _sc.OnRecvSimobjectData += OnData;
        }
        catch (COMException ex)
        {
            // the sim is still starting: try again on the next tick
            Log.Debug("SimConnect", $"connect failed: {ex.Message}");
            _sc = null;
        }
        catch (Exception ex)
        {
            Log.Warn("SimConnect", $"connect failed: {ex.Message}");
            _sc = null;
        }
    }

    private void OnOpen(Microsoft.FlightSimulator.SimConnect.SimConnect sc, SIMCONNECT_RECV_OPEN data)
    {
        try
        {
            (string name, string units)[] fields =
            {
                ("SIM ON GROUND", "Bool"), ("GROUND VELOCITY", "knots"), ("AIRSPEED INDICATED", "knots"),
                ("INDICATED ALTITUDE", "feet"), ("PLANE ALT ABOVE GROUND", "feet"), ("BRAKE PARKING POSITION", "Bool"),
                ("SIMULATION RATE", "number"), ("PLANE LATITUDE", "degrees"), ("PLANE LONGITUDE", "degrees"),
                ("FUEL TOTAL QUANTITY WEIGHT", "pounds"), ("MAX GROSS WEIGHT", "pounds"),
                ("TOTAL WEIGHT", "pounds"), ("GEAR HANDLE POSITION", "Bool"), ("PRESSURE ALTITUDE", "feet"),
                ("VERTICAL SPEED", "feet per minute"), ("PLANE BANK DEGREES", "degrees"), ("PLANE HEADING DEGREES TRUE", "degrees"),
                ("FLAPS HANDLE PERCENT", "percent"), ("G FORCE", "GForce"), ("PLANE PITCH DEGREES", "degrees"),
                ("ABSOLUTE TIME", "seconds"), ("EMPTY WEIGHT", "pounds"),
                ("AMBIENT WIND DIRECTION", "degrees"), ("AMBIENT WIND VELOCITY", "knots"), ("GPS GROUND TRUE TRACK", "degrees"),
                ("ZULU TIME", "seconds"), ("ZULU DAY OF YEAR", "number"),
                ("STALL WARNING", "Bool"),
                ("GENERAL ENG COMBUSTION:1", "Bool"), ("GENERAL ENG COMBUSTION:2", "Bool"),
                ("GENERAL ENG COMBUSTION:3", "Bool"), ("GENERAL ENG COMBUSTION:4", "Bool"),
            };
            for (int i = 0; i < fields.Length; i++)
                sc.AddToDataDefinition(Definitions.Guard, fields[i].name, fields[i].units, SIMCONNECT_DATATYPE.FLOAT64, 0.0f, (uint)i);
            sc.RegisterDataDefineStruct<FsaGuardData>(Definitions.Guard);

            sc.AddToDataDefinition(Definitions.AircraftInfo, "ATC MODEL", null, SIMCONNECT_DATATYPE.STRING256, 0.0f, 0);
            sc.AddToDataDefinition(Definitions.AircraftInfo, "TITLE", null, SIMCONNECT_DATATYPE.STRING256, 0.0f, 1);
            sc.AddToDataDefinition(Definitions.AircraftInfo, "WING SPAN", "feet", SIMCONNECT_DATATYPE.FLOAT64, 0.0f, 2);
            sc.RegisterDataDefineStruct<AircraftInfo>(Definitions.AircraftInfo);
            sc.MapClientEventToSimEvent(Events.PauseSet, "PAUSE_SET");
            sc.RequestDataOnSimObject(Requests.AircraftInfo, Definitions.AircraftInfo, SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_PERIOD.SECOND, SIMCONNECT_DATA_REQUEST_FLAG.CHANGED, 0, 0, 0);

            IsConnected = true;
            Log.Info("SimConnect", $"connected to {data.szApplicationName}");
            if (_guardWanted) SetGuardPeriod(SIMCONNECT_PERIOD.SECOND);
            ConnectionChanged?.Invoke(true);
        }
        catch (Exception ex)
        {
            Log.Warn("SimConnect", $"setup failed: {ex.Message}");
            // left half set up, the connection was never retried (no sim figures for the rest of the session):
            // dropped here, so the next tick connects again
            Disconnect("setup failed");
        }
    }

    private void OnData(Microsoft.FlightSimulator.SimConnect.SimConnect sc, SIMCONNECT_RECV_SIMOBJECT_DATA data)
    {
        switch ((Requests)data.dwRequestID)
        {
            case Requests.Guard:
                FsaGuardDataReceived?.Invoke(this, (FsaGuardData)data.dwData[0]);
                break;
            case Requests.AircraftInfo:
                var info = (AircraftInfo)data.dwData[0];
                CurrentAircraftTitle = info.Title?.Trim() ?? "";
                CurrentAircraftIcaoType = ExtractIcaoFromAtcModel(info.AtcModel);
                CurrentAircraftWingspanFt = info.WingSpanFt > 0 && info.WingSpanFt < 400 ? info.WingSpanFt : 0;
                Log.Debug("SimConnect", $"aircraft '{CurrentAircraftTitle}', ATC MODEL '{info.AtcModel}' -> '{CurrentAircraftIcaoType}'");
                break;
        }
    }

    /// <summary>Pauses the simulator (PAUSE_SET 1); false when not connected or the call failed.</summary>
    public bool PauseSimulator() => SetPause(true);

    /// <summary>Releases the simulator's pause (PAUSE_SET 0); false when not connected or the call failed.</summary>
    public bool ResumeSimulator() => SetPause(false);

    private bool SetPause(bool on)
    {
        if (!IsConnected || _sc == null) return false;
        try
        {
            _sc.TransmitClientEvent(SIMCONNECT_OBJECT_ID_USER, Events.PauseSet, on ? 1u : 0u, SimConnectGroup.Default,
                SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("SimConnect", $"pause failed: {ex.Message}");
            return false;
        }
    }

    private enum SimConnectGroup { Default = 1 }

    private void SetGuardPeriod(SIMCONNECT_PERIOD period)
    {
        if (!IsConnected || _sc == null) return;
        try
        {
            _sc.RequestDataOnSimObject(Requests.Guard, Definitions.Guard, SIMCONNECT_OBJECT_ID_USER,
                period, SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
        }
        catch (Exception ex)
        {
            Log.Debug("SimConnect", $"guard request ({period}) failed: {ex.Message}");
        }
    }

    /// <summary>"TT:ATCCOM.AC_MODEL_B77W.0.text" or "ATCCOM.AC_MODEL B77W.0.text" → B77W; a bare "A20N" stays; else "".</summary>
    public static string ExtractIcaoFromAtcModel(string? rawAtcModel)
    {
        if (string.IsNullOrWhiteSpace(rawAtcModel)) return "";
        string s = rawAtcModel.Trim();
        var token = Regex.Match(s, @"AC_MODEL[ _]([A-Za-z0-9]{2,6})", RegexOptions.IgnoreCase);
        if (token.Success) return token.Groups[1].Value.ToUpperInvariant();
        return Regex.IsMatch(s, @"^[A-Za-z][A-Za-z0-9]{1,5}$") ? s.ToUpperInvariant() : "";
    }

    private void Receive()
    {
        try { _sc?.ReceiveMessage(); }
        catch (COMException) { Disconnect("the connection was lost"); }
    }

    private void Disconnect(string why)
    {
        bool was = IsConnected;
        IsConnected = false;
        try { _sc?.Dispose(); } catch { }
        _sc = null;
        CurrentAircraftIcaoType = "";
        CurrentAircraftWingspanFt = 0;
        Log.Info("SimConnect", $"disconnected: {why}");
        if (was) ConnectionChanged?.Invoke(false);
    }

    public void Dispose()
    {
        _retry.Stop();
        _retry.Dispose();
        try { _sc?.Dispose(); } catch { }
        _sc = null;
        _window.DestroyHandle();
    }

    private sealed class MessageWindow : NativeWindow
    {
        private readonly SimConnectManager _owner;
        public MessageWindow(SimConnectManager owner) { _owner = owner; CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_USER_SIMCONNECT) _owner.Receive();
            else base.WndProc(ref m);
        }
    }
}
