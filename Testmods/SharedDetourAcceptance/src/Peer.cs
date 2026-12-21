using APIShared;
using APIShared.NativeSites;
using System;

[assembly: System.Reflection.AssemblyVersion("0.2.0")]

// Independently compiled consumer. Only controlled calls on the test thread are modified.
public static class DetourPeer
{
    [ThreadStatic] public static bool Testing;
    public static void Register()
    {
        var target = new DetourTarget("FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2",
            0x5C2D0, new byte[] { 0x48,0x89,0x5C,0x24,8,0x48,0x89,0x74,0x24,16 }, DetourSignature.Int32PointerThreeInt32);
        var item = new DetourRegistration(target, "peer", null,
            (ref DetourCall c) => { if (Testing) c.Result *= 3; }, 20);
        if (!ApiShared.ForMod("SharedDetourPeer_Serp").TryRegisterGroup("test", new[] { item }, out _, out var reason))
            throw new InvalidOperationException(reason);
    }
}
