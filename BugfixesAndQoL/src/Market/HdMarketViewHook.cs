using APIShared.Presentation;
using APIShared.GameModes;
// Feature: Restore Stronghold Crusader HD's product cycle in the detailed market view.
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using Noesis;
using System;
using System.Reflection;

namespace BugfixesAndQoL
{
    internal sealed class HdMarketViewHook : IDisposable
    {
        private const int TradepostTradePanel = 57;

        private delegate void ImageSetterDelegate(MainViewModel self, ImageSource image);
        private delegate void SpriteWidthDelegate(MainViewModel self, int sprite, int scale);

        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private Hook previousImageHook;
        private Hook nextImageHook;
        private Hook previousWidthHook;
        private Hook nextWidthHook;
        private ImageSetterDelegate previousImageTrampoline;
        private ImageSetterDelegate nextImageTrampoline;
        private SpriteWidthDelegate previousWidthTrampoline;
        private SpriteWidthDelegate nextWidthTrampoline;
        private int[] orderSnapshot;
        private MainViewModel suppressedViewModel;
        private int suppressedWriteCount;
        private bool suppressionObserved;
        private bool missingMarketSpriteLogged;
        private bool disposed;
        private bool published;

        public HdMarketViewHook(ManualLogSource log, BugfixesAndQoLViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            UpdateOrder(settings.MarketGoodsOrder);

            try
            {
                previousImageHook = new Hook(
                    FindSetter(nameof(MainViewModel.TradePrevGoodsImage)),
                    (ImageSetterDelegate)PreviousImageHook);
                previousImageTrampoline = previousImageHook.GenerateTrampoline<ImageSetterDelegate>();
                nextImageHook = new Hook(
                    FindSetter(nameof(MainViewModel.TradeNextGoodsImage)),
                    (ImageSetterDelegate)NextImageHook);
                nextImageTrampoline = nextImageHook.GenerateTrampoline<ImageSetterDelegate>();
                previousWidthHook = new Hook(
                    FindMethod(typeof(MainViewModel), nameof(MainViewModel.SetSpriteWidth3), typeof(int), typeof(int)),
                    (SpriteWidthDelegate)PreviousWidthHook);
                previousWidthTrampoline = previousWidthHook.GenerateTrampoline<SpriteWidthDelegate>();
                nextWidthHook = new Hook(
                    FindMethod(typeof(MainViewModel), nameof(MainViewModel.SetSpriteWidth4), typeof(int), typeof(int)),
                    (SpriteWidthDelegate)NextWidthHook);
                nextWidthTrampoline = nextWidthHook.GenerateTrampoline<SpriteWidthDelegate>();

                if (!PresentationEvents.TryRegister(PresentationOperation.MarketCycleGoods, BugfixesAndQoLPlugin.PluginGuid,
                    "HdMarketNavigation", BeforeMarketCycle, null, out string reason)) throw new InvalidOperationException(reason);
                if (!PresentationEvents.TryRegister(PresentationOperation.GuiChecks, BugfixesAndQoLPlugin.PluginGuid,
                    "HdMarketIcons", BeforeGuiUpdate, AfterGuiUpdate, out reason)) throw new InvalidOperationException(reason);
            }
            catch
            {
                Dispose();
                throw;
            }

            published = true;
            Shared.DebugLogHelper.LogDebug(log, "Bugfixes and QoL HD market view hooks installed.");
        }

        internal void UpdateOrder(int[] order)
        {
            // The setting may change while a map is open; publish one validated immutable snapshot.
            orderSnapshot = MarketGoodsOrderDefinition.CloneOrDefault(order);
        }

        public void Dispose()
        {
            if (disposed || published)
                return;

            disposed = true;
            nextWidthHook?.Undo();
            nextWidthHook?.Dispose();
            nextWidthHook = null;
            previousWidthHook?.Undo();
            previousWidthHook?.Dispose();
            previousWidthHook = null;
            nextImageHook?.Undo();
            nextImageHook?.Dispose();
            nextImageHook = null;
            previousImageHook?.Undo();
            previousImageHook?.Dispose();
            previousImageHook = null;
            Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/HdMarketViewHook/Dispose", "Bugfixes and QoL HD market view hooks disposed.");
        }

        private static MethodInfo FindSetter(string propertyName)
        {
            PropertyInfo property = typeof(MainViewModel).GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            MethodInfo setter = property?.GetSetMethod();
            if (property?.PropertyType != typeof(ImageSource) || setter == null)
                throw new MissingMethodException(typeof(MainViewModel).FullName, "set_" + propertyName);
            return setter;
        }

        private static MethodInfo FindMethod(Type type, string methodName, params Type[] parameterTypes)
        {
            MethodInfo method = type.GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                parameterTypes,
                null);

            if (method == null || method.ReturnType != typeof(void))
                throw new MissingMethodException(type.FullName, methodName);

            return method;
        }

        private void BeforeMarketCycle(PresentationPreEventArgs args)
        {
            if (!published || args.SkipOriginalFunction || args.Replacement != null ||
                !settings.EnableClientFeatures || !settings.HdMarketView || !MapEditorTradepostSelection.IsControlled()) return;

            MainViewModel view = args.ViewModel;
            var state = GameData.Instance?.lastGameState;
            if (view == null || state == null ||
                !TryGetTradeableNeighbor(state.trading_current_goods, GetCycleDirection(args.Parameter), out _)) return;

            // Let the shared Market observers see this operation, including the completion of the replacement.
            args.Replacement = parameter => CycleTradeGoods(view, parameter);
        }

        private static int GetCycleDirection(object parameter) => Convert.ToInt32(parameter as string) == 0 ? -1 : 1;

        private void CycleTradeGoods(MainViewModel view, object parameter)
        {
            // Use the final direction after all Pre observers have run. If it has no HD neighbor, use the stock one.
            int direction = GetCycleDirection(parameter);
            var state = GameData.Instance.lastGameState;
            if (!TryGetTradeableNeighbor(state.trading_current_goods, direction, out int targetGood))
                targetGood = direction < 0 ? state.trading_prev_goods : state.trading_next_goods;

            try
            {
                EngineInterface.GameAction(
                    Enums.GameActionCommand.SetCurrentTradedGood,
                    state.in_structure,
                    targetGood);

                if ((int)((UIElement)view.HUDBuildingPanel.RefTradePost_Trade_Auto).Visibility == 2)
                {
                    EngineInterface.GameAction(Enums.GameActionCommand.Autotrade_Apply, 0, 0);
                    view.HUDBuildingPanel.initAutoTrade(targetGood);
                }
            }
            catch (Exception ex)
            {
                // A failed refresh can follow a successful native action. Never send a second navigation command.
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/HdMarketViewHook/CycleTradeGoods", $"Bugfixes and QoL HD market navigation failed: {ex}");
            }
        }

        private void BeforeGuiUpdate(PresentationPreEventArgs args)
        {
            if (!published || args.SkipOriginalFunction) return;
            MainViewModel viewModel = null;
            int previousSpriteId = -1;
            int nextSpriteId = -1;
            ImageSource previousIcon = null;
            ImageSource nextIcon = null;
            bool ready = false;
            try
            {
                if (settings.EnableClientFeatures && settings.HdMarketView &&
                    GameData.Instance?.lastGameState != null &&
                    GameData.Instance.lastGameState.app_sub_mode == TradepostTradePanel &&
                    MapEditorTradepostSelection.IsControlled())
                {
                    viewModel = MainViewModel.Instance;
                    int currentGood = GameData.Instance.lastGameState.trading_current_goods;
                    if (viewModel != null &&
                        TryGetTradeableNeighbor(currentGood, -1, out int previousGood) &&
                        TryGetTradeableNeighbor(currentGood, 1, out int nextGood))
                    {
                        ready = TryResolveNeighborIcon(viewModel, previousGood, out previousSpriteId, out previousIcon) &&
                            TryResolveNeighborIcon(viewModel, nextGood, out nextSpriteId, out nextIcon);
                        if (!ready && !missingMarketSpriteLogged)
                        {
                            missingMarketSpriteLogged = true;
                            Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/HdMarketViewHook/BeforeGuiUpdate.kept-vanilla-market-neighbor", "Bugfixes and QoL kept Vanilla market-neighbor icons because a configured goods sprite was unavailable.");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/HdMarketViewHook/BeforeGuiUpdate.hd-market-icon-preparation", $"Bugfixes and QoL HD market icon preparation failed: {ex}");
            }

            if (!ready) return;
            var scope = new MarketIconScope { PreviousSuppressed = suppressedViewModel, View = viewModel,
                PreviousSpriteId = previousSpriteId, NextSpriteId = nextSpriteId, PreviousIcon = previousIcon, NextIcon = nextIcon };
            args.State = scope;
            suppressedWriteCount = 0;
            suppressedViewModel = viewModel;
        }

        private sealed class MarketIconScope
        {
            internal MainViewModel PreviousSuppressed, View;
            internal int PreviousSpriteId, NextSpriteId;
            internal ImageSource PreviousIcon, NextIcon;
        }

        private void AfterGuiUpdate(PresentationPostEventArgs args)
        {
            if (!(args.State is MarketIconScope scope)) return;
            suppressedViewModel = scope.PreviousSuppressed;
            if (!args.OriginalCompleted) return;
            if (!suppressionObserved)
            {
                suppressionObserved = true;
                if (suppressedWriteCount == 4)
                    Shared.DebugLogHelper.LogDebug(log,
                        "Bugfixes and QoL HD market UI writes suppressed after startup cleanup.");
                else
                    Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/HdMarketViewHook/AfterGuiUpdate.ui-suppression-intercepted-4", $"Bugfixes and QoL HD market UI suppression intercepted {suppressedWriteCount}/4 Vanilla writes; check managed hook compatibility.");
            }

            try
            {
                SetNeighborIcon(scope.View, scope.PreviousSpriteId, scope.PreviousIcon, isPrevious: true);
                SetNeighborIcon(scope.View, scope.NextSpriteId, scope.NextIcon, isPrevious: false);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/HdMarketViewHook/AfterGuiUpdate.icon-update-failed", $"Bugfixes and QoL HD market icon update failed: {ex}");
            }
        }

        private void PreviousImageHook(MainViewModel self, ImageSource image)
        {
            if (ReferenceEquals(self, suppressedViewModel))
                suppressedWriteCount++;
            else
                previousImageTrampoline(self, image);
        }

        private void NextImageHook(MainViewModel self, ImageSource image)
        {
            if (ReferenceEquals(self, suppressedViewModel))
                suppressedWriteCount++;
            else
                nextImageTrampoline(self, image);
        }

        private void PreviousWidthHook(MainViewModel self, int sprite, int scale)
        {
            if (ReferenceEquals(self, suppressedViewModel))
                suppressedWriteCount++;
            else
                previousWidthTrampoline(self, sprite, scale);
        }

        private void NextWidthHook(MainViewModel self, int sprite, int scale)
        {
            if (ReferenceEquals(self, suppressedViewModel))
                suppressedWriteCount++;
            else
                nextWidthTrampoline(self, sprite, scale);
        }

        private bool TryGetTradeableNeighbor(int currentGood, int direction, out int neighborGood)
        {
            return MarketGoodsOrderDefinition.TryGetTradeableNeighborValidated(
                orderSnapshot,
                currentGood,
                direction,
                IsTradeable,
                out neighborGood);
        }

        private static bool IsTradeable(int good)
        {
            short[] tradeBuyAmounts = GameData.Instance?.lastGameState?.trade_buy_amounts;
            return tradeBuyAmounts != null &&
                good >= 0 &&
                good < tradeBuyAmounts.Length &&
                tradeBuyAmounts[good] >= 0;
        }

        private static bool TryResolveNeighborIcon(
            MainViewModel viewModel,
            int good,
            out int spriteId,
            out ImageSource icon)
        {
            spriteId = -1;
            icon = null;
            if (viewModel?.GameSprites == null)
                return false;

            spriteId = (int)viewModel.goodsSpriteEnumFromGoodsEnum((Enums.Goods)good);
            if (spriteId < 0 || spriteId >= viewModel.GameSprites.Count ||
                viewModel.GameSpriteDims == null ||
                spriteId >= viewModel.GameSpriteDims.GetLength(0) ||
                viewModel.GameSpriteDims.GetLength(1) < 2)
                return false;

            icon = viewModel.GameSprites[spriteId];
            return (BaseComponent)(object)icon != (BaseComponent)null;
        }

        private static void SetNeighborIcon(
            MainViewModel viewModel,
            int spriteId,
            ImageSource icon,
            bool isPrevious)
        {
            if (isPrevious)
            {
                if (!ReferenceEquals(viewModel.TradePrevGoodsImage, icon))
                    viewModel.TradePrevGoodsImage = icon;
                if (viewModel.SpriteWidth3 != viewModel.GameSpriteDims[spriteId, 0] * 50 / 100 ||
                    viewModel.SpriteHeight3 != viewModel.GameSpriteDims[spriteId, 1] * 50 / 100)
                    viewModel.SetSpriteWidth3(spriteId, 50);
            }
            else
            {
                if (!ReferenceEquals(viewModel.TradeNextGoodsImage, icon))
                    viewModel.TradeNextGoodsImage = icon;
                if (viewModel.SpriteWidth4 != viewModel.GameSpriteDims[spriteId, 0] * 50 / 100 ||
                    viewModel.SpriteHeight4 != viewModel.GameSpriteDims[spriteId, 1] * 50 / 100)
                    viewModel.SetSpriteWidth4(spriteId, 50);
            }
        }
    }
}
