# CastlePlanner release status

**Status:** code newer

- Release: [v0.8.56](https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/releases/tag/CastlePlanner/v0.8.56)
- Release commit: [7ba50d3](https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/commit/7ba50d38cf64aeea7a4b7f9fc528aaabd56fc762)
- Current main commit: [cb8b862](https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/commit/cb8b862a595adc15f88f2dd9de90f0fdaefeba6e)

## Relevant changed files

- `Shared/Runtime/Gameplay/StoragePlacementBackend.cs`

## Diff

```diff
diff --git a/Shared/Runtime/Gameplay/StoragePlacementBackend.cs b/Shared/Runtime/Gameplay/StoragePlacementBackend.cs
index e6fa807ff..1b4def879 100644
--- a/Shared/Runtime/Gameplay/StoragePlacementBackend.cs
+++ b/Shared/Runtime/Gameplay/StoragePlacementBackend.cs
@@ -192,10 +192,11 @@ namespace Shared
             return IsPresent(building.r_AliveState) ? null : "alive-state-mismatch";
         }
 
-        internal void ObserveValidation(BuildingPlacementValidationEventArgs args)
+        internal void ObserveValidation(BuildingPlacementValidationEventArgs args,
+            (int PlayerId, int X, int Y, eMappers Mapper, int Size, byte Mode, bool CustomRules)? effective)
         {
             Stack<Capture> stack = captures.Value;
-            if (stack.Count != 0) stack.Peek().Validation?.Observe(args);
+            if (stack.Count != 0) stack.Peek().Validation?.Observe(args, effective);
         }
 
         public StorageCreateResult TryCreate(StoragePlacement placement, out string reason)
@@ -312,40 +313,47 @@ namespace Shared
             private int depth;
             private int calls;
             private bool customValidation;
-            private BuildingPlacementValidationEventArgs pre;
+            private bool matchingPre;
             private int? reasonBefore;
             private (int State, int Reason)? result;
 
             internal ValidationObservation(int playerId, StoragePlacement placement, Func<(int State, int Reason)?> read)
             { this.playerId = playerId; this.placement = placement; this.read = read; }
 
-            internal void Observe(BuildingPlacementValidationEventArgs args)
+            internal void Observe(BuildingPlacementValidationEventArgs args,
+                (int PlayerId, int X, int Y, eMappers Mapper, int Size, byte Mode, bool CustomRules)? effective = null)
             {
                 if (args.Phase == EventHookPhase.Pre)
                 {
                     calls++;
                     depth++;
                     if (depth != 1 || !MatchesAttempt(args)) return;
-                    pre = args;
+                    matchingPre = true;
                     reasonBefore = Read()?.Reason;
                     return;
                 }
                 if (args.Phase != EventHookPhase.Post || depth == 0) return;
-                if (--depth != 0 || pre == null) return;
-                // Post uses the original arguments. The mutable Pre object still holds
-                // the arguments that subscribers supplied to the native validator.
-                if (MatchesAttempt(args) && MatchesAttempt(pre))
+                if (--depth != 0 || !matchingPre) return;
+                matchingPre = false;
+                // Post carries the original arguments. The final Pre copy was taken after
+                // every observer and before the Extender could reuse the event object.
+                if (effective.HasValue && MatchesAttempt(args))
                 {
-                    result = Read();
-                    customValidation = pre.CustomValidationRules;
+                    var input = effective.Value;
+                    if (MatchesAttempt(input.PlayerId, input.X, input.Y, input.Mapper, input.Size, input.Mode))
+                    {
+                        result = Read();
+                        customValidation = input.CustomRules;
+                    }
                 }
-                pre = null;
             }
 
             private bool MatchesAttempt(BuildingPlacementValidationEventArgs args) =>
-                args.PlayerId == playerId && args.Mappers == placement.Mapper &&
-                args.TileX == placement.X && args.TileY == placement.Y &&
-                args.Unknown1 == placement.Size && args.Unknown2 == 0;
+                MatchesAttempt(args.PlayerId, args.TileX, args.TileY, args.Mappers, args.Unknown1, args.Unknown2);
+
+            private bool MatchesAttempt(int actor, int x, int y, eMappers mapper, int size, byte mode) =>
+                actor == playerId && mapper == placement.Mapper && x == placement.X && y == placement.Y &&
+                size == placement.Size && mode == 0;
 
             private (int State, int Reason)? Read()
             {
```
