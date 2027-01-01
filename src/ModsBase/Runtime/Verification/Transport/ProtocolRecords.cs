using System.Diagnostics.CodeAnalysis;

namespace DojinshiShop.ModsBase.Runtime.Verification;

[SuppressMessage("Design", "CA1051", Justification = "Internal Protocol v2 data transfer records.")]
internal static class ProtocolRecords
{
    internal sealed class Start
    {
        public int schema = 2;
        public string runId = "";
        public string mode = "";
        public string profileId = "";
        public string profileSha256 = "";
        public bool sandboxAccepted;
    }

    internal sealed class Result
    {
        public int schema = 2;
        public string runId = "";
        public string modGuid = "";
        public string checkId = "";
        public string status = "";
        public string reasonCode = "";
        public string detail = "";
    }

    internal sealed class Summary
    {
        public int schema = 2;
        public string runId = "";
        public string modGuid = "";
        public int passed;
        public int failed;
        public int skipped;
        public int expected;
    }

    internal sealed class Complete
    {
        public int schema = 2;
        public string runId = "";
        public string mode = "";
        public string profileId = "";
        public string profileSha256 = "";
        public string status = "";
        public string reasonCode = "";
        public string detail = "";
        public int failedModules;
        public int exceptions;
        public Suite[] suites = [];
    }

    internal sealed class Suite
    {
        public string modGuid = "";
        public string[] moduleIds = [];
        public string[] methodSignatures = [];
        public int patchedMethods;
        public string registrationSha256 = "";
    }
}
