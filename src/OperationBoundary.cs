namespace APIbridge
{
    // Main-thread requests are serialized. Once native work starts, an exception
    // cannot prove that nothing happened and must never authorize replay.
    internal static class OperationBoundary
    {
        internal static bool Invoked { get; private set; }
        internal static void Reset() { Invoked = false; }
        internal static void Touch() { Invoked = true; }
    }
}
