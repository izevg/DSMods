using BepInEx.Logging;

internal static class ProbeCases
{
    internal static void RequireShippingProtocolPrefix()
    {
        using var source = new ManualLogSource("ModProbe");
        var message = new LogEventArgs("[ModSmoke] START {}", LogLevel.Info, source);
        Program.Require(
            string.Equals(
                message.ToString(),
                "[Info   :  ModProbe] [ModSmoke] START {}",
                System.StringComparison.Ordinal
            ),
            "shipping BepInEx protocol prefix"
        );
    }
}
