using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using MonoMod.Utils;

namespace VanillaQoL
{
    internal static class SafeTranspiler
    {
        internal static IEnumerable<CodeInstruction> Run(string owner, string id, IEnumerable<CodeInstruction> input,
            Func<IEnumerable<CodeInstruction>, IEnumerable<CodeInstruction>> transform, ManualLogSource log, Action<bool> notify)
        {
            var original = input.ToList();
            try
            {
                var result = transform(original.Select(i => new CodeInstruction(i)).ToList()).ToList();
                notify(true);
                return result;
            }
            catch (Exception ex)
            {
                notify(false);
                log.LogError(id + ": " + ex);
                return original;
            }
        }
    }

    internal sealed class SafeIlHook
    {
        private ILHook handle;
        internal bool IsApplied { get; private set; }
        internal event Action<SafeIlHook> Rebuilt;

        internal static bool TryInstall(string owner, string id, MethodBase target, ILContext.Manipulator edit,
            ManualLogSource log, out SafeIlHook installed, out string failure)
        {
            var item = new SafeIlHook();
            try
            {
                using (var method = new DynamicMethodDefinition(target))
                using (var context = new ILContext(method.Definition))
                {
                    context.ReferenceBag = RuntimeILReferenceBag.Instance;
                    context.Invoke(edit);
                    method.Generate();
                }
                item.handle = new ILHook(target, il => item.Apply(il, edit, id, log),
                    new ILHookConfig { ID = id, ManualApply = true });
                item.handle.Apply();
                Plugin.Keep(item);
                installed = item;
                failure = item.IsApplied ? null : "Transformation failed";
                return item.IsApplied;
            }
            catch (Exception ex)
            {
                installed = null;
                failure = ex.ToString();
                log.LogError(id + ": " + failure);
                return false;
            }
        }

        // These edits insert/replace instructions and may allocate locals or move labels.
        private void Apply(ILContext il, ILContext.Manipulator edit, string id, ManualLogSource log)
        {
            var body = il.Body;
            var saved = body.Instructions.Select(i => new { Node = i, i.OpCode,
                Operand = i.Operand is Array a ? a.Clone() : i.Operand }).ToArray();
            var labels = il.Labels.Select(l => new { Label = l, l.Target }).ToArray();
            int locals = body.Variables.Count;
            try
            {
                edit(il);
                IsApplied = true;
            }
            catch (Exception ex)
            {
                IsApplied = false;
                body.Instructions.Clear();
                foreach (var old in saved)
                {
                    old.Node.OpCode = old.OpCode;
                    old.Node.Operand = old.Operand;
                    body.Instructions.Add(old.Node);
                }
                foreach (var old in labels) old.Label.Target = old.Target;
                while (body.Variables.Count > locals) body.Variables.RemoveAt(body.Variables.Count - 1);
                log.LogError(id + ": " + ex);
            }
            try { Rebuilt?.Invoke(this); }
            catch (Exception ex) { log.LogError(id + ": " + ex); }
        }
    }
}
