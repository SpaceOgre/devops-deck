"""Writes the invented file contents of pull request !4821 for the diff viewer (fixtures/default).

Each changed file gets its old side (at the iteration's common commit) and its new side (the change's blob) as
.blob files, which the fixture handler serves as bytes. Everything here is invented: the code, names and numbers.
The sides are chosen to show what the diff viewer handles: edits with word changes, an added and a deleted file, a
rename with edits, a change of line endings only (CRLF to LF), a change of encoding (UTF-8 with a byte order mark to
without), a missing newline at the end, tabs, a binary image and a very long path.

Run from the repository root:  python tools/fixtures/make_diff_4821.py
"""

import struct
import zlib
from pathlib import Path

OUT = Path("fixtures/default/pullrequests/blobs/4821")

RETRY_BUDGET_OLD = """using System;
using System.Threading;

namespace Sample.Export;

/// <summary>How many retries the export may still spend in the current window.</summary>
public sealed class RetryBudget
{
    private readonly int _limit;
    private readonly TimeSpan _window;
    private int _spent;
    private DateTimeOffset _windowStart;

    public RetryBudget(int limit, TimeSpan window)
    {
        _limit = limit;
        _window = window;
        _windowStart = DateTimeOffset.MinValue;
    }

    /// <summary>Retries left in the current window.</summary>
    public int Remaining => Math.Max(0, _limit - _spent);

    /// <summary>Spends one retry; false when none is left.</summary>
    public bool TrySpend(DateTimeOffset now)
    {
        if (now - _windowStart >= _window)
        {
            _windowStart = now;
            _spent = 0;
        }

        if (_spent >= _limit)
        {
            return false;
        }

        Interlocked.Increment(ref _spent);
        return true;
    }

    /// <summary>Starts a new window at once.</summary>
    public void Reset()
    {
        _spent = 0;
        _windowStart = DateTimeOffset.MinValue;
    }
}
"""

RETRY_BUDGET_NEW = """using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Sample.Export;

/// <summary>How many retries each tenant's export may still spend in the current window.</summary>
public sealed class RetryBudget
{
    private readonly int _limitPerTenant;
    private readonly TimeSpan _window;
    private readonly ConcurrentDictionary<string, TenantBudget> _tenants = new(StringComparer.Ordinal);

    public RetryBudget(int limitPerTenant, TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limitPerTenant);
        _limitPerTenant = limitPerTenant;
        _window = window;
    }

    /// <summary>Retries left for <paramref name="tenantId"/> in the current window.</summary>
    public int Remaining(string tenantId) =>
        _tenants.TryGetValue(tenantId, out var budget) ? budget.Remaining : _limitPerTenant;

    /// <summary>Spends one of the tenant's retries; false when none is left.</summary>
    public bool TrySpend(string tenantId, DateTimeOffset now)
    {
        var budget = _tenants.GetOrAdd(tenantId, _ => new TenantBudget(_limitPerTenant, _window));
        return budget.TrySpend(now);
    }

    /// <summary>Tenants with a budget, for the export dashboard.</summary>
    public int TenantCount => _tenants.Count;

    /// <summary>Starts a new window at once for one tenant, or for all of them.</summary>
    public void Reset(string? tenantId = null)
    {
        if (tenantId is null)
        {
            _tenants.Clear();
            return;
        }

        // A tenant reset while an export runs keeps spending from a fresh budget.
        _tenants.TryRemove(tenantId, out _);
    }
}
"""

EXPORT_WORKER = """using System;
using System.Threading;
using System.Threading.Tasks;

namespace Sample.Export;

/// <summary>Runs the queued exports one at a time.</summary>
public sealed class ExportWorker(IExportQueue queue, RetryBudget budget, TimeProvider time)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var job = await queue.NextAsync(cancellationToken);
            try
            {
                await job.RunAsync(cancellationToken);
            }
            catch (ExportFailedException) when (budget.TrySpend(job.TenantId, time.GetUtcNow()))
            {
                await queue.RequeueAsync(job, cancellationToken);
            }
        }
    }
}
"""

TENANT_BUDGET = """using System;
using System.Threading;

namespace Sample.Export;

/// <summary>One tenant's retries in the current window.</summary>
internal sealed class TenantBudget(int limit, TimeSpan window)
{
    private readonly Lock _gate = new();
    private int _spent;
    private DateTimeOffset _windowStart = DateTimeOffset.MinValue;

    public int Remaining
    {
        get
        {
            lock (_gate)
            {
                return Math.Max(0, limit - _spent);
            }
        }
    }

    public bool TrySpend(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (now - _windowStart >= window)
            {
                _windowStart = now;
                _spent = 0;
            }

            if (_spent >= limit)
            {
                return false;
            }

            _spent++;
            return true;
        }
    }
}
"""

RETRY_POLICY = """using System;

namespace Sample.Export;

/// <summary>The old fixed retry policy: three tries, a minute apart.</summary>
public static class RetryPolicy
{
    public const int MaxAttempts = 3;

    public static TimeSpan Delay(int attempt) => TimeSpan.FromMinutes(attempt);

    public static bool ShouldRetry(int attempt, Exception error) =>
        attempt < MaxAttempts && error is not OperationCanceledException;
}
"""

RETRY_OPTIONS_OLD = """namespace Sample.Export;

/// <summary>Retry settings, from the export section of the configuration.</summary>
public sealed class RetryOptions
{
    public int Limit { get; set; } = 20;

    public int WindowMinutes { get; set; } = 60;

    public bool Enabled { get; set; } = true;
}
"""

RETRY_OPTIONS_NEW = """namespace Sample.Export.Options;

/// <summary>Retry settings, from the export section of the configuration.</summary>
public sealed class ExportRetryOptions
{
    public int LimitPerTenant { get; set; } = 20;

    public int WindowMinutes { get; set; } = 60;

    public bool Enabled { get; set; } = true;
}
"""

# Tabs on purpose (the diff shows them at four columns); the old side has no newline at the end.
RETRY_TS_OLD = """export interface RetryBudgetView {
\tlimit: number;
\tremaining: number;
}

export function describeBudget(view: RetryBudgetView): string {
\tif (view.remaining === 0) {
\t\treturn "No retries left";
\t}
\treturn `${view.remaining} of ${view.limit} retries left`;
}"""

RETRY_TS_NEW = """export interface RetryBudgetView {
\ttenantId: string;
\tlimit: number;
\tremaining: number;
}

export function describeBudget(view: RetryBudgetView): string {
\tif (view.remaining === 0) {
\t\treturn `No retries left for ${view.tenantId}`;
\t}
\treturn `${view.remaining} of ${view.limit} retries left for ${view.tenantId}`;
}

export const byTenant = (views: RetryBudgetView[]): Map<string, RetryBudgetView> =>
\tnew Map(views.map((v) => [v.tenantId, v]));
"""

YAML_OLD = """# Export worker deployment settings (invented).
name: export-worker
replicas: 2
env:
  EXPORT__RETRY__LIMIT: "20"
  EXPORT__RETRY__WINDOWMINUTES: "60"
resources:
  cpu: 250m
  memory: 256Mi
"""

YAML_NEW = """# Export worker deployment settings (invented).
name: export-worker
replicas: 3
env:
  EXPORT__RETRY__LIMITPERTENANT: "20"
  EXPORT__RETRY__WINDOWMINUTES: "60"
resources:
  cpu: 250m
  memory: 384Mi
"""

SCHEMA_JSON = """{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "title": "TenantScopedExportRetryBudgetSnapshot",
  "description": "Generated: one tenant's retry budget as the export dashboard reads it.",
  "type": "object",
  "required": ["tenantId", "limit", "remaining", "windowStart"],
  "properties": {
    "tenantId": { "type": "string" },
    "limit": { "type": "integer", "minimum": 0 },
    "remaining": { "type": "integer", "minimum": 0 },
    "windowStart": { "type": "string", "format": "date-time" },
    "resetBy": { "type": ["string", "null"] }
  },
  "additionalProperties": false
}
"""


def png(width: int, height: int) -> bytes:
    """A small invented PNG: four coloured bands (retry budget states), no text."""
    colours = [(0x2E, 0x7D, 0x32), (0xF9, 0xA8, 0x25), (0xC6, 0x28, 0x28), (0x61, 0x61, 0x61)]
    rows = b""
    for y in range(height):
        band = colours[min(3, y * 4 // height)]
        rows += b"\x00" + bytes(band) * width
    def chunk(kind: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    header = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b"")


def write(name: str, data: bytes) -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / name).write_bytes(data)


def utf8(text: str, bom: bool = False, crlf: bool = False) -> bytes:
    if crlf:
        text = text.replace("\n", "\r\n")
    return (b"\xef\xbb\xbf" if bom else b"") + text.encode("utf-8")


def without(text: str, part: str) -> str:
    assert part in text
    return text.replace(part, "")


# The two files as iteration 2 had them, the old side of "Since my last review" (iteration 3 added the rest).
RETRY_BUDGET_SINCE = without(
    without(RETRY_BUDGET_NEW, """    /// <summary>Tenants with a budget, for the export dashboard.</summary>
    public int TenantCount => _tenants.Count;

"""),
    """        // A tenant reset while an export runs keeps spending from a fresh budget.
""")

TENANT_BUDGET_SINCE = TENANT_BUDGET.replace("""            lock (_gate)
            {
                return Math.Max(0, limit - _spent);
            }
""", """            return Math.Max(0, limit - _spent);
""")


def main() -> None:
    write("RetryBudget.cs.old.blob", utf8(RETRY_BUDGET_OLD))
    write("RetryBudget.cs.new.blob", utf8(RETRY_BUDGET_NEW))
    write("RetryBudget.cs.since.blob", utf8(RETRY_BUDGET_SINCE))
    write("TenantBudget.cs.since.blob", utf8(TENANT_BUDGET_SINCE))
    write("ExportWorker.cs.old.blob", utf8(EXPORT_WORKER, crlf=True))
    write("ExportWorker.cs.new.blob", utf8(EXPORT_WORKER))
    write("TenantBudget.cs.new.blob", utf8(TENANT_BUDGET))
    write("RetryPolicy.cs.old.blob", utf8(RETRY_POLICY))
    write("RetryOptions.cs.old.blob", utf8(RETRY_OPTIONS_OLD))
    write("ExportRetryOptions.cs.new.blob", utf8(RETRY_OPTIONS_NEW))
    write("retryBudget.ts.old.blob", utf8(RETRY_TS_OLD))
    write("retryBudget.ts.new.blob", utf8(RETRY_TS_NEW))
    write("export-worker.yaml.old.blob", utf8(YAML_OLD, bom=True))
    write("export-worker.yaml.new.blob", utf8(YAML_NEW))
    write("retry-budget-states.png.new.blob", png(64, 32))
    write("snapshot.schema.json.new.blob", utf8(SCHEMA_JSON))


if __name__ == "__main__":
    main()
