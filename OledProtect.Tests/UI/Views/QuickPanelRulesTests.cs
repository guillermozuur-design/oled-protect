using OledProtect.UI.Views;
using static OledProtect.UI.Views.QuickPanelRow;

namespace OledProtect.Tests.UI.Views
{
    /// <summary>The quick panel's choices (docs/GEDRAG.md rule 1 for the Oogrust row, rules 17-22 for Werkmodus).</summary>
    public class QuickPanelRulesTests
    {
        [Fact]
        public void Rule17_BeschermingAndWerkmodus_AreOneOnOffRow()
        {
            var rows = QuickPanelRules.Layout(hasEyeComfort: true, hasTv: true, hasBrightness: true);

            Assert.Single(rows, r => r == WorkMode);
            Assert.True(QuickPanelRules.IsToggle(WorkMode));
            Assert.True(QuickPanelRules.IsToggle(EyeComfort));
            Assert.All(rows.Where(r => r is not (WorkMode or EyeComfort)), r => Assert.False(QuickPanelRules.IsToggle(r)));
        }

        [Fact]
        public void Rule17_ChoosingWerkmodus_FlipsIt_WhetherOnOrOff()
        {
            // On: choosing it turns it off (protection works again), off: turns it on. Never "just close".
            Assert.False(QuickPanelRules.ChoosingJustCloses(isActive: true, isToggle: QuickPanelRules.IsToggle(WorkMode)));
            Assert.False(QuickPanelRules.ChoosingJustCloses(isActive: false, isToggle: QuickPanelRules.IsToggle(WorkMode)));
        }

        [Fact]
        public void Rule18_WerkmodusOn_ShowsTheEndTime_WhenThereIsOne()
        {
            var untilUtc = new DateTime(2026, 12, 1, 14, 30, 0, DateTimeKind.Utc);

            Assert.Equal($"tot {untilUtc.ToLocalTime():HH:mm}", QuickPanelRules.WorkModeDetail(isOn: true, untilUtc));
            Assert.Null(QuickPanelRules.WorkModeDetail(isOn: true, untilUtc: null));
            Assert.Null(QuickPanelRules.WorkModeDetail(isOn: false, untilUtc));
        }

        [Fact]
        public void Rule19_RowOrder_WithEverything()
        {
            Assert.Equal(
                [WorkMode, EyeComfort, Separator, Starfield, Flights, Tv, Separator, Brightness, Settings],
                QuickPanelRules.Layout(hasEyeComfort: true, hasTv: true, hasBrightness: true));
        }

        [Fact]
        public void Rule19_RowOrder_LeavesOutWhatIsNotThere()
        {
            Assert.Equal(
                [WorkMode, Separator, Starfield, Flights, Separator, Settings],
                QuickPanelRules.Layout(hasEyeComfort: false, hasTv: false, hasBrightness: false));
            Assert.Equal(
                [WorkMode, EyeComfort, Separator, Starfield, Flights, Separator, Brightness, Settings],
                QuickPanelRules.Layout(hasEyeComfort: true, hasTv: false, hasBrightness: true));
        }

        [Fact]
        public void Rule19_WithoutHelderheid_TheSecondLineStandsAboveInstellingen()
        {
            var rows = QuickPanelRules.Layout(hasEyeComfort: true, hasTv: true, hasBrightness: false);

            Assert.Equal([WorkMode, EyeComfort, Separator, Starfield, Flights, Tv, Separator, Settings], rows);
        }

        [Fact]
        public void Rule01_OogrustStandsDirectlyUnderWerkmodus()
        {
            var rows = QuickPanelRules.Layout(hasEyeComfort: true, hasTv: false, hasBrightness: false);
            Assert.Equal(rows.ToList().IndexOf(WorkMode) + 1, rows.ToList().IndexOf(EyeComfort));
        }

        [Fact]
        public void Rule20_ThePanelOpensOnTheTopRow_Werkmodus()
        {
            Assert.Equal(0, QuickPanelRules.StartIndex);
            Assert.Equal(WorkMode, QuickPanelRules.Layout(hasEyeComfort: true, hasTv: true, hasBrightness: true)[QuickPanelRules.StartIndex]);
        }

        [Fact]
        public void Rule20_LettingGoWithoutMoving_ChoosesNothing_EvenOnAnOnOffRow()
        {
            var cursor = new QuickPanelCursor(rowCount: 7);

            Assert.Equal(QuickPanelRules.StartIndex, cursor.Index);
            Assert.False(cursor.Moved);
            Assert.False(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: false, isToggle: true));
            Assert.False(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: true, isToggle: true));
            Assert.False(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: false, isToggle: false));
        }

        [Fact]
        public void Rule20_LettingGoAfterMoving_FlipsAnOnOffRow_AlsoWhileItIsOn()
        {
            var cursor = new QuickPanelCursor(rowCount: 7);
            cursor.Next(); // onto Oogrust (rule 1)

            Assert.Equal(1, cursor.Index);
            Assert.True(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: true, isToggle: true));
            Assert.True(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: false, isToggle: true));
            // An action row.
            Assert.True(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: false, isToggle: false));
        }

        [Fact]
        public void Rule20_TappingAFullRoundBackToWerkmodus_ChoosesIt()
        {
            // The panel opens on Werkmodus; the only keyboard way to choose it is to tap all the way round.
            var rows = QuickPanelRules.Layout(hasEyeComfort: true, hasTv: false, hasBrightness: true).Count(r => r != Separator);
            var cursor = new QuickPanelCursor(rows);

            for (int tap = 0; tap < rows; tap++)
                cursor.Next();

            Assert.Equal(QuickPanelRules.StartIndex, cursor.Index);
            Assert.True(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: false, isToggle: QuickPanelRules.IsToggle(WorkMode)));
            Assert.True(QuickPanelRules.ChooseOnRelease(cursor.Moved, isActive: true, isToggle: QuickPanelRules.IsToggle(WorkMode)));
        }

        [Fact]
        public void Rule20_HoldingAgainAfterALetGo_StartsANewRound_AndTheMouseIsNoHotkeyMove()
        {
            var cursor = new QuickPanelCursor(rowCount: 5);
            cursor.Next();
            cursor.StartHolding();

            Assert.False(cursor.Moved);
            cursor.MoveTo(3);
            Assert.False(cursor.Moved);
            Assert.Equal(3, cursor.Index);

            cursor.Resize(2); // a row went away (e.g. the TV was unplugged)
            Assert.Equal(1, cursor.Index);
        }

        [Fact]
        public void Rule21_AfterAnOnOffRow_ThePanelStaysAMoment_AfterAnAction_ItClosesRightAway()
        {
            Assert.True(QuickPanelRules.StaysOpenToShowNewState(QuickPanelRules.IsToggle(WorkMode)));
            Assert.True(QuickPanelRules.StaysOpenToShowNewState(QuickPanelRules.IsToggle(EyeComfort)));
            Assert.False(QuickPanelRules.StaysOpenToShowNewState(QuickPanelRules.IsToggle(Starfield)));
            Assert.False(QuickPanelRules.StaysOpenToShowNewState(QuickPanelRules.IsToggle(Settings)));
        }

        [Fact]
        public void Rule01_ClickingOogrustWhileOn_FlipsIt_ButAnActiveNonToggleRow_JustCloses()
        {
            Assert.False(QuickPanelRules.ChoosingJustCloses(isActive: true, isToggle: true));
            Assert.True(QuickPanelRules.ChoosingJustCloses(isActive: true, isToggle: false));
            Assert.False(QuickPanelRules.ChoosingJustCloses(isActive: false, isToggle: false));
        }
    }
}
