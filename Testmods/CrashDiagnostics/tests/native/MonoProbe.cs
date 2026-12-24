namespace CrashDiagnostics.Tests
{
    public static class MonoProbe
    {
        public static int Compute(int input) { return input * 2; }

        public static byte[] Allocate() { return new byte[512 * 1024]; }
    }
}
