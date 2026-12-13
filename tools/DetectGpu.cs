using ArcaneDesktop;

static class DetectGpu
{
    static int Main()
    {
        try { return Hardware.Recommendation(Hardware.Discover()); }
        catch { return 0; }
    }
}
