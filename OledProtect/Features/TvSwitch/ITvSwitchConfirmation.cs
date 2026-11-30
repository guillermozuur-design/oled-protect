namespace OledProtect.Features.TvSwitch
{
    /// <summary>Asks on the TV whether the picture is fine, so a black screen switches back on its own.</summary>
    public interface ITvSwitchConfirmation
    {
        /// <summary>
        /// Shows the question with a countdown. True when the user confirmed in time, false when the time ran out.
        /// </summary>
        /// <param name="note">An extra line to show (e.g. that the chosen mode was refused), or null.</param>
        Task<bool> ConfirmAsync(string? note, TimeSpan timeout);
    }
}
