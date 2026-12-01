namespace OledProtect.UI.Views
{
    /// <summary>The kinds of row in the quick panel, in the order <see cref="QuickPanelRules.Layout"/> gives them.</summary>
    public enum QuickPanelRow
    {
        WorkMode,
        EyeComfort,
        Separator,
        Starfield,
        Flights,
        Tv,
        Brightness,
        Settings,
    }

    /// <summary>
    /// The choices the quick panel makes, apart from the window itself (so they can be tested): which rows it shows
    /// and in what order, where the highlight starts, and what letting go of the hotkey or clicking a row does
    /// (docs/GEDRAG.md rules 1 and 17-22).
    /// </summary>
    public static class QuickPanelRules
    {
        /// <summary>
        /// The rows top to bottom (rule 19): Werkmodus, Oogrust, a line, Sterrenzicht, Vliegtuigradar, TV (when
        /// there is one), a line, Helderheid, Instellingen. Werkmodus is a single on/off row; there is no separate
        /// Bescherming row any more (rule 17). Rows that are not available (no Oogrust, no TV, no brightness control)
        /// are left out; the second line stands above Helderheid, or above Instellingen when there is no Helderheid.
        /// </summary>
        public static IReadOnlyList<QuickPanelRow> Layout(bool hasEyeComfort, bool hasTv, bool hasBrightness)
        {
            var rows = new List<QuickPanelRow> { QuickPanelRow.WorkMode };
            if (hasEyeComfort) rows.Add(QuickPanelRow.EyeComfort);
            rows.Add(QuickPanelRow.Separator);
            rows.Add(QuickPanelRow.Starfield);
            rows.Add(QuickPanelRow.Flights);
            if (hasTv) rows.Add(QuickPanelRow.Tv);
            rows.Add(QuickPanelRow.Separator);
            if (hasBrightness) rows.Add(QuickPanelRow.Brightness);
            rows.Add(QuickPanelRow.Settings);
            return rows;
        }

        /// <summary>Werkmodus and Oogrust are on/off rows: choosing one flips it (rules 1 and 17).</summary>
        public static bool IsToggle(QuickPanelRow row) => row is QuickPanelRow.WorkMode or QuickPanelRow.EyeComfort;

        /// <summary>
        /// What stands behind the Werkmodus row: "tot HH:mm" (local time) while it is on with an end time, else
        /// nothing (rule 18).
        /// </summary>
        public static string? WorkModeDetail(bool isOn, DateTime? untilUtc) =>
            isOn && untilUtc is { } until ? $"tot {until.ToLocalTime():HH:mm}" : null;

        /// <summary>The panel opens with the highlight on the top row, Werkmodus, whatever is on (rule 20).</summary>
        public const int StartIndex = 0;

        /// <summary>
        /// Letting go of the hotkey chooses the highlighted row only when the highlight was moved (rule 20), unless
        /// it is an action row that is already on. An on/off row is always chosen: it flips, also while it is on.
        /// "Moved" means the hotkey was tapped, also when a full round brings the highlight back where it started:
        /// that is how Werkmodus, the top row the panel opens on, is chosen with the keyboard.
        /// </summary>
        public static bool ChooseOnRelease(bool moved, bool isActive, bool isToggle) =>
            moved && (isToggle || !isActive);

        /// <summary>Choosing an on/off row flips it; only a non-toggle row that is somehow on just closes the panel.</summary>
        public static bool ChoosingJustCloses(bool isActive, bool isToggle) => isActive && !isToggle;

        /// <summary>
        /// After choosing an on/off row the panel stays open a moment to show the new state, then closes (rule 21).
        /// An action row (screensaver, TV, settings) closes it right away.
        /// </summary>
        public static bool StaysOpenToShowNewState(bool isToggle) => isToggle;
    }

    /// <summary>
    /// Where the highlight is and whether it was moved since the hotkey was last held down (rule 20).
    /// </summary>
    public sealed class QuickPanelCursor(int rowCount)
    {
        public int Index { get; private set; } = QuickPanelRules.StartIndex;

        /// <summary>The hotkey was tapped since it was held down, so letting go chooses (see ChooseOnRelease).</summary>
        public bool Moved { get; private set; }

        public int RowCount { get; private set; } = Math.Max(1, rowCount);

        /// <summary>The hotkey was tapped again: one row on, wrapping round to the top.</summary>
        public void Next()
        {
            Index = (Index + 1) % RowCount;
            Moved = true;
        }

        /// <summary>The hotkey is held down again after a let-go: a new round of hold-to-choose starts here.</summary>
        public void StartHolding() => Moved = false;

        /// <summary>The mouse or a choice put the highlight on a row; that is not a hotkey move.</summary>
        public void MoveTo(int index) => Index = Math.Clamp(index, 0, RowCount - 1);

        /// <summary>The rows were rebuilt (a row appeared or went away): keep the highlight inside them.</summary>
        public void Resize(int rowCount)
        {
            RowCount = Math.Max(1, rowCount);
            Index = Math.Min(Index, RowCount - 1);
        }
    }
}
