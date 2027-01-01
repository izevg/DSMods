using System;
using System.Globalization;
using System.Text;
using BepInEx.Logging;

namespace DojinshiShop.ModsBase.Runtime.Verification;

internal static class ProbeLog
{
    private static readonly ManualLogSource Source = BepInEx.Logging.Logger.CreateLogSource(
        "ModProbe"
    );

    internal static void Start(ProtocolRecords.Start value)
    {
        var record = Begin("[ModSmoke] START", value.schema, value.runId);
        AppendField(record, "mode", value.mode);
        AppendField(record, "profileId", value.profileId);
        AppendField(record, "profileSha256", value.profileSha256);
        record.Append(",\"sandboxAccepted\":").Append(value.sandboxAccepted ? "true" : "false");
        Write(record);
    }

    internal static void Result(ProtocolRecords.Result value)
    {
        var record = Begin("[ModVerify] RESULT", value.schema, value.runId);
        AppendField(record, "modGuid", value.modGuid);
        AppendField(record, "checkId", value.checkId);
        AppendField(record, "status", value.status);
        AppendField(record, "reasonCode", value.reasonCode);
        AppendField(record, "detail", value.detail);
        Write(record);
    }

    internal static void Summary(ProtocolRecords.Summary value)
    {
        var record = Begin("[ModVerify] SUMMARY", value.schema, value.runId);
        AppendField(record, "modGuid", value.modGuid);
        AppendField(record, "passed", value.passed);
        AppendField(record, "failed", value.failed);
        AppendField(record, "skipped", value.skipped);
        AppendField(record, "expected", value.expected);
        Write(record);
    }

    internal static void Complete(ProtocolRecords.Complete value)
    {
        var record = Begin("[ModSmoke] COMPLETE", value.schema, value.runId);
        AppendField(record, "mode", value.mode);
        AppendField(record, "profileId", value.profileId);
        AppendField(record, "profileSha256", value.profileSha256);
        AppendField(record, "status", value.status);
        AppendField(record, "reasonCode", value.reasonCode);
        AppendField(record, "detail", value.detail);
        AppendField(record, "failedModules", value.failedModules);
        AppendField(record, "exceptions", value.exceptions);
        record.Append(",\"suites\":[");
        for (int i = 0; i < value.suites.Length; i++)
        {
            if (i > 0)
                record.Append(',');
            AppendSuite(record, value.suites[i]);
        }
        record.Append(']');
        Write(record);
    }

    internal static void Diagnostic(Exception error) =>
        Source.LogError("[ModProbeDiag] " + Clean(error.ToString()));

    internal static string Clean(string message) =>
        message
            .Replace("[ModSmoke]", "ModSmoke", StringComparison.Ordinal)
            .Replace("[ModVerify]", "ModVerify", StringComparison.Ordinal);

    private static StringBuilder Begin(string kind, int schema, string runId)
    {
        var record = new StringBuilder(kind)
            .Append(" {\"schema\":")
            .Append(schema.ToString(CultureInfo.InvariantCulture));
        AppendField(record, "runId", runId);
        return record;
    }

    private static void Write(StringBuilder record) =>
        Source.LogInfo(record.Append('}').ToString());

    private static void AppendSuite(StringBuilder record, ProtocolRecords.Suite value)
    {
        record.Append("{\"modGuid\":");
        AppendString(record, value.modGuid);
        AppendField(record, "moduleIds", value.moduleIds);
        AppendField(record, "methodSignatures", value.methodSignatures);
        AppendField(record, "patchedMethods", value.patchedMethods);
        AppendField(record, "registrationSha256", value.registrationSha256);
        record.Append('}');
    }

    private static void AppendField(StringBuilder record, string name, string value)
    {
        AppendFieldName(record, name);
        AppendString(record, value);
    }

    private static void AppendField(StringBuilder record, string name, int value)
    {
        AppendFieldName(record, name);
        record.Append(value.ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendField(StringBuilder record, string name, string[] values)
    {
        AppendFieldName(record, name);
        record.Append('[');
        for (int i = 0; i < values.Length; i++)
        {
            if (i > 0)
                record.Append(',');
            AppendString(record, values[i]);
        }
        record.Append(']');
    }

    private static void AppendFieldName(StringBuilder record, string name) =>
        record.Append(",\"").Append(name).Append("\":");

    private static void AppendString(StringBuilder record, string value)
    {
        record.Append('"');
        foreach (char character in value)
        {
            var escape = character switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\b' => "\\b",
                '\f' => "\\f",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => null,
            };
            if (escape is not null)
                record.Append(escape);
            else if (character < ' ' || char.IsSurrogate(character))
                record
                    .Append("\\u")
                    .Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
            else
                record.Append(character);
        }
        record.Append('"');
    }

    internal static void Flush()
    {
        foreach (ILogListener listener in BepInEx.Logging.Logger.Listeners)
        {
            if (listener is DiskLogListener disk)
            {
                disk.LogWriter?.Flush();
            }
        }
    }
}
