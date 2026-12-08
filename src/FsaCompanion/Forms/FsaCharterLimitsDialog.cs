using System.Drawing;
using System.Windows.Forms;

namespace FsaCompanion.Forms;

/// <summary>
/// The charter step "limits": the passengers and cargo FS Airlines may load, each optional. It took the place of the
/// limit boxes on the old Charter page (2026-12-08), so a charter is one chain of steps from Fly to an airport.
/// Enter (Next) keeps what is shown; the cargo limit covers the packages loaded when booking as well.
/// </summary>
public sealed class FsaCharterLimitsDialog : Form
{
    private readonly CheckBox _limitPax = new() { Text = "Limit &passengers to", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly NumericUpDown _pax = new() { Minimum = 0, Maximum = 1000, Width = 90, AccessibleName = "Passenger limit" };
    private readonly CheckBox _limitCargo = new() { Text = "Limit &cargo to (kg), including packages loaded when booking", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly NumericUpDown _cargo = new() { Minimum = 0, Maximum = 200000, Increment = 500, Width = 110 };

    public int? PassengerLimit => _limitPax.Checked ? (int)_pax.Value : null;
    public int? CargoLimitKg => _limitCargo.Checked ? (int)_cargo.Value : null;

    public FsaCharterLimitsDialog(string title, string note, int? passengers, int? cargoKg, decimal cargoStartKg, string cargoName)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        var col = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(10) };
        // a read-only box, not a label: it is in the tab order, so a screen reader reaches it
        col.Controls.Add(new TextBox { ReadOnly = true, Multiline = true, Width = 560, Height = 60, Text = note, AccessibleName = "About the limits", BorderStyle = BorderStyle.FixedSingle, TabStop = true });
        var r1 = new FlowLayoutPanel { AutoSize = true };
        r1.Controls.Add(_limitPax); r1.Controls.Add(_pax);
        var r2 = new FlowLayoutPanel { AutoSize = true };
        r2.Controls.Add(_limitCargo); r2.Controls.Add(_cargo);
        col.Controls.Add(r1); col.Controls.Add(r2);
        var ok = new Button { Text = "&Next", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var r3 = new FlowLayoutPanel { AutoSize = true };
        r3.Controls.Add(ok); r3.Controls.Add(cancel);
        col.Controls.Add(r3);
        Controls.Add(col);
        AcceptButton = ok;
        CancelButton = cancel;

        _cargo.AccessibleName = cargoName;
        _limitPax.Checked = passengers is int;
        if (passengers is int p) _pax.Value = Math.Clamp(p, (int)_pax.Minimum, (int)_pax.Maximum);
        _limitCargo.Checked = cargoKg is int;
        _cargo.Value = Math.Clamp(cargoKg is int c ? c : cargoStartKg, _cargo.Minimum, _cargo.Maximum);
        _pax.Enabled = _limitPax.Checked;
        _cargo.Enabled = _limitCargo.Checked;
        _limitPax.CheckedChanged += (_, _) => _pax.Enabled = _limitPax.Checked;
        _limitCargo.CheckedChanged += (_, _) => _cargo.Enabled = _limitCargo.Checked;
        Shown += (_, _) => _limitPax.Focus();
    }
}
