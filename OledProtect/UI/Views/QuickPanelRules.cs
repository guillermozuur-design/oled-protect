namespace OledProtect.UI.Views
{
    /// <summary>
    /// The choices the quick panel makes, apart from the window itself (so they can be tested): how many rows are
    /// modes, where the highlight starts, and what letting go of the hotkey or clicking a row does.
    /// </summary>
    public static class QuickPanelRules
    {
        /// <summary>
        /// The mode rows come first: Bescherming, Werkmodus and, when Oogrust is there, Oogrust right under Werkmodus
        /// (rule 1). Choosing one keeps the panel open a moment to show the new state; a line follows them.
        /// </summary>
        public static int ModeCount(bool hasEyeComfort) => hasEyeComfort ? 3 : 2;

        /// <summary>
        /// The highlight starts on the current mode (Bescherming or Werkmodus), never on an on/off row such as
        /// Oogrust that happens to be on.
        /// </summary>
        public static int StartIndex(IReadOnlyList<(bool IsActive, bool IsToggle)> rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].IsActive && !rows[i].IsToggle) return i;
            }

            return 0;
        }

        /// <summary>
        /// Letting go of the hotkey chooses the highlighted row when the highlight was moved, unless it is a mode
        /// that is already on. An on/off row (Oogrust) is always chosen: it flips, also while it is on.
        /// </summary>
        public static bool ChooseOnRelease(int index, int indexAtPress, bool isActive, bool isToggle) =>
            index != indexAtPress && (isToggle || !isActive);

        /// <summary>Choosing a mode that is already on just closes the panel; an on/off row flips instead.</summary>
        public static bool ChoosingJustCloses(bool isActive, bool isToggle) => isActive && !isToggle;
    }
}
