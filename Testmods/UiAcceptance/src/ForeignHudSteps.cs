using System.Collections.Generic;
using APIShared;
using CrusaderDE;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;

namespace InGameTestFramework
{
    internal static class ForeignHudSteps
    {
        internal static IEnumerable<Wait> Check(Step step)
        {
            bool paused = step.Arg(0) == "paused";
            var players = GamePlayerManagerAPI.Instance;
            if (step.Arg(0) == "own")
            {
                var ids = OwnTroops();
                Runner.Require(ids.Count > 0 && players.SetSelectedChimps(ids), "own troop selection unavailable");
                yield return new Until("own selection", () => players.GetSelectedChimpsCount(1) > 0);
                yield return new Until("vanilla troop panel", () => MainViewModel.Instance.Show_HUD_Troops);
                Runner.Require(!Visible(1), "foreign portrait covers own troops");
                yield break;
            }
            yield return new Until("third player's lord", () => FindThirdOwner() > 0);
            int third = FindThirdOwner();
            AcceptLog.Info("FOREIGN_LORDS owners=1,2," + third);
            if (Runner.Active.Role == "client")
            {
                Runner.Require(WorldActions.Local() == 2, "expected client at position two");
                int host = players.GetLordUnitId(1), ai = players.GetLordUnitId(third);
                Runner.Require(host > 0 && ai > 0 && host != ai, "missing host or AI lord");
                if (step.Arg(0) == "seed")
                {
                    Seed(host, ai, 1, third);
                    MarkedUnitSelectionAPI.RequestResync(FrameworkPlugin.Missions.Current.SessionId);
                    yield return new Until("client selection", () => Visible(1) && Visible(2));
                }
                Verify(host, ai, true, true);
                Runner.Require(Visible(1) && Visible(2), "host click changed client HUD");
                yield break;
            }
            Runner.Require(WorldActions.Local() == 1 &&
                players.IsLocalPaused() == paused, "foreign HUD needs the fixed skirmish and expected pause state");
            int first = players.GetLordUnitId(2), second = players.GetLordUnitId(third);
            Runner.Require(first > 0 && second > 0 && first != second, "two distinct foreign lords required");
            foreach (bool keep in new[] { false, true })
            {
                Seed(first, second, 2, third);
                MarkedUnitSelectionAPI.RequestResync(FrameworkPlugin.Missions.Current.SessionId);
                yield return new Until("two foreign portraits", () => Visible(1) && Visible(2));
                yield return new Delay(350);
                if (paused && !keep)
                {
                    Click(MouseButton.Middle);
                    yield return new Delay(650);
                    Verify(first, second, true, true);
                    GameSteps.CaptureScreenshot("foreign-before");
                    yield return new Delay(500);
                }
                Click(keep ? MouseButton.Left : MouseButton.Right);
                yield return new Until("one foreign portrait", () => Visible(1) && !Visible(2));
                Verify(first, second, keep, !keep);
                var label = MainViewModel.Instance.IngameUI.FindName("ForeignTroopOwner1") as TextBlock;
                Runner.Require(label?.Text == (keep ? "P2" : "P" + third), "unexpected owner shown after click");
                if (paused && !keep)
                {
                    // Noesis visibility changes before Unity presents the updated map and HUD.
                    yield return new Delay(450);
                    Verify(first, second, false, true);
                    GameSteps.CaptureScreenshot("foreign-after");
                }
                yield return new Delay(600);
                Click(MouseButton.Right);
                yield return new Until("foreign panel closed", () => !MainViewModel.Instance.Show_HUD_Troops && !Visible(1));
                Verify(first, second, false, false);
                Runner.Require(players.IsLocalPaused() == paused, "filter changed pause");
                AcceptLog.Info("FOREIGN_FILTER_PASS paused=" + paused + " keep=" + keep);
            }
        }

        private static List<int> OwnTroops()
        {
            var ids = new List<int>();
            lock (WorldActions.Engine())
            {
                var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                for (int i = 0; i < units.Length; i++)
                {
                    ref GameUnit unit = ref units[i];
                    if (unit.r_ControllableForPlayerId != 1 || !UnitAccess.IsReallyAlive(in unit)) continue;
                    if (i == 0) AcceptLog.Info("FIRST_OWN_UNIT " + unit.r_UnitChimp);
                    if (unit.r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER || unit.r_UnitChimp == eChimps.CHIMP_TYPE_LORD)
                        ids.Add(i + 1);
                }
            }
            AcceptLog.Info("OWN_TROOPS " + string.Join(",", ids));
            return ids;
        }

        // MP can assign an AI to a non-contiguous player slot.
        private static int FindThirdOwner()
        {
            lock (WorldActions.Engine())
            {
                var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                for (int i = 0; i < units.Length; i++)
                {
                    ref GameUnit unit = ref units[i];
                    int owner = unit.r_ControllableForPlayerId;
                    if (owner > 2 && unit.r_UnitChimp == eChimps.CHIMP_TYPE_LORD &&
                        UnitAccess.IsReallyAlive(in unit) && GamePlayerManagerAPI.Instance.GetLordUnitId(owner) == i + 1)
                        return owner;
                }
                return 0;
            }
        }

        // Supply only the local marks in a disposable test world. No command, tribe or owner changes.
        private static unsafe void Seed(int first, int second, int owner, int third)
        {
            lock (WorldActions.Engine())
            {
                var api = GameUnitManagerAPI.Instance;
                var units = api.GetUnitsAsSpan();
                for (int i = 0; i < units.Length; i++)
                    Runner.Require(units[i].r_UnitHover == 0, "selection was not empty");
                foreach (int id in new[] { first, second })
                {
                    ref GameUnit unit = ref units[id - 1];
                    Runner.Require(UnitAccess.IsReallyAlive(in unit) && unit.r_UnitChimp == eChimps.CHIMP_TYPE_LORD &&
                        unit.r_ControllableForPlayerId == (id == first ? owner : third) && unit.r_UnitSelected == 0,
                        "unexpected lord identity or command selection");
                    unit.r_UnitHover = 1;
                }
                api.GetUnitManager().Pointer->r_HoveredChimpsCount = 2;
            }
        }

        private static void Verify(int first, int second, bool left, bool right)
        {
            lock (WorldActions.Engine())
            {
                var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                Runner.Require((units[first - 1].r_UnitHover != 0) == left &&
                    (units[second - 1].r_UnitHover != 0) == right &&
                    units[first - 1].r_UnitSelected == 0 && units[second - 1].r_UnitSelected == 0,
                    "incorrect owner removed or synchronized selection changed");
            }
        }

        private static FrameworkElement Image(int index) =>
            MainViewModel.Instance.IngameUI.FindName("ForeignTroopImage" + index) as FrameworkElement;

        private static bool Visible(int index) => Image(index)?.IsVisible == true;

        private static void Click(MouseButton button)
        {
            var image = Image(1);
            var point = image.PointToScreen(new Point((float)image.ActualWidth / 2, (float)image.ActualHeight / 2));
            int x = (int)point.X, y = (int)point.Y;
            var input = FatControler.instance.NGview;
            input.MouseMove(x, y);
            input.MouseButtonDown(x, y, button);
            input.MouseButtonUp(x, y, button);
            AcceptLog.Info("FOREIGN_CLICK " + button + " at " + x + "," + y);
        }
    }
}
