namespace Hyperway.Input
{
    public readonly struct DiagnosticRequest
    {
        public bool Runtime { get; }
        public bool Camera { get; }
        public string Failure { get; }
        public int DeadlineExitCode => Runtime || Camera ? 1 : 0;

        public DiagnosticRequest(bool runtime, bool camera, bool noCamera)
        {
            Runtime = runtime;
            Camera = camera;
            Failure =
                runtime && camera ? "conflicting-diagnostic-probes"
                : camera && noCamera ? "camera-probe-requires-camera"
                : "";
        }
    }
}
