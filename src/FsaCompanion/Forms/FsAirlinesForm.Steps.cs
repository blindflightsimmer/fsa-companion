namespace FsaCompanion.Forms;

/// <summary>The step line of a dialog's title: "Step 2: Aircraft for BVI123", or "Step 2 of 4: ..." when the number
/// of steps is known before the first one is asked.</summary>
internal static class FsaSteps
{
    public static string Title(int step, string what, int total = 0) =>
        step <= 0 ? what : total >= step ? $"Step {step} of {total}: {what}" : $"Step {step}: {what}";
}

/// <summary>
/// The booking chains (fly into, charter, move, Flight suggestions, a challenge, a tour) ask several questions one
/// after another, each in its own dialog. Each dialog's title starts with its step, so a pilot who was interrupted
/// knows where they are; the screen reader reads the title itself, nothing is spoken for it. How many steps there will
/// be depends on the answers (a move, an aircraft to move, a charter instead), so the titles say "Step N", never a
/// total that could turn out wrong.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private int _chainDepth;
    private int _chainStep;
    private string? _chainNote;

    /// <summary>Start of a chain of questions (or a part of one: nested chains count on from the outer one). Dispose
    /// at its end. The steps are numbered from 1 again once the outermost chain has ended.</summary>
    private IDisposable BeginChain() => new ChainScope(this);

    private sealed class ChainScope : IDisposable
    {
        private readonly FsAirlinesForm _form;
        private bool _done;

        public ChainScope(FsAirlinesForm form) { _form = form; form._chainDepth++; }

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--_form._chainDepth > 0) return;
            _form._chainStep = 0;
            // a sentence kept for the next dialog that never came (the chain ended without one): said after all,
            // behind whatever the chain's end said
            if (_form._chainNote is { } note)
            {
                _form._chainNote = null;
                if (!_form.IsDisposed) _form._announcer.AnnounceWithQueue(note);
            }
        }
    }

    /// <summary>The next step's title inside a chain; outside one, <paramref name="plain"/> (or the words themselves).</summary>
    private string Step(string what, string? plain = null) =>
        _chainDepth > 0 ? FsaSteps.Title(++_chainStep, what) : plain ?? what;

    /// <summary>
    /// A sentence the pilot must have before the next question (a rule of the challenge, the tour's leg). Speaking it
    /// just before a dialog opens cut it off; it is shown IN the next dialog of the chain instead: the first line of
    /// its list (read with the arrows, and on a braille display) and part of what is read when the dialog opens, or
    /// the start of a question box's text. Outside a chain it is simply spoken.
    /// </summary>
    private void NoteForNextDialog(string sentence)
    {
        if (string.IsNullOrWhiteSpace(sentence)) return;
        if (_chainDepth == 0) { _announcer.AnnounceWithQueue(sentence); return; }
        _chainNote = _chainNote == null ? sentence.Trim() : _chainNote + " " + sentence.Trim();
    }

    /// <summary>The kept sentence, handed to the dialog that shows it (null when there is none).</summary>
    private string? TakeNote()
    {
        string? note = _chainNote;
        _chainNote = null;
        return note;
    }

    /// <summary>The kept sentence in front of a question box's text.</summary>
    private string WithNote(string text) => TakeNote() is { } note ? note + "\n\n" + text : text;
}
