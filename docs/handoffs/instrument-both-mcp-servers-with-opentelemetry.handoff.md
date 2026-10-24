# Instrument both MCP servers with OpenTelemetry

## Goal

Make both MCP servers, `src/TeamsMcp` and `src/AzureDevOpsMcp`, observable enough to troubleshoot and to
performance-test through OpenTelemetry:

- trace a failing tool call end to end, from the MCP request through every outbound HTTP call to Graph or Azure
  DevOps, tied to the same `req=N` the log file and the error message already carry;
- time each tool call and each outbound request, per tool and per endpoint, in a form a dashboard can aggregate.

The data must reach the user's OTel stack (collector, Loki, Grafana, Jaeger) when an OTLP endpoint is
configured, and the servers must behave exactly as today when none is.

## Why

The user asked for instrumentation solid enough for troubleshooting and performance testing. Today the
servers have no OpenTelemetry at all: nothing under `src/` references `OpenTelemetry`, `ActivitySource` or
`Meter`. Diagnosis runs entirely on the compact log file and its stderr twin (`Logging.cs` in each server), with
`req=N` correlating an MCP error to its lines. That works for one failure read by hand; it gives no spans to
follow across outbound calls and no timings to aggregate.

## Files

- `src/TeamsMcp/Logging.cs`, `src/AzureDevOpsMcp/Logging.cs`: `CompactLoggerProvider`, the file and stderr
  sinks, `TeamsMcpLog` / `AdoMcpLog` (`ContentArg`, `Arg`), and the event names.
- `src/TeamsMcp/Program.cs`, `src/AzureDevOpsMcp/Program.cs`: host setup, where logging providers are
  registered and `BuildMcpHost` chooses the transport.
- The `Run` wrapper and the outbound HTTP paths in each server: the Graph client setup in Teams
  (`GraphContext`), `AdoClient` in Azure DevOps.
- `docs/observability.md`: the stack, line format, content rules, event vocabulary, levels, triage order.
- `.claude/skills/mcp-log-diagnostics/SKILL.md`: log paths, the `selftest` recipe, stable event names, `req=N`
  correlation.
- `tests/`: the logging-stack tests in both test projects.
- `CLAUDE.md` and `.claude/rules/tool-conventions.md`: the shared-convention rule and the tool conventions.
- `~/.claude/dispatch-setup.md` (outside the repo, read only): where the OTel stack runs and how to reach it.

## Constraints

- **stdout belongs to the MCP transport.** No exporter, console sink or diagnostic output may write to stdout in
  server mode. No `AddConsole()`, no console exporter.
- **Content stays out of telemetry** unless `TEAMS_MCP_LOG_CONTENT` / `ADO_MCP_LOG_CONTENT` is `true`: span
  attributes, span events, metric tags and exported log records follow the same rules as the log file
  (`ContentArg` for content, lengths only otherwise). Watch the HTTP client instrumentation: request and response
  bodies, and query strings that carry search text, must not be recorded.
- **Never emit tokens.** Strip or never capture the `Authorization` header and anything from the credential.
- **Both servers in parallel, no shared library.** Per `CLAUDE.md`, the code is duplicated on purpose; change
  both copies the same way. `ToolListing.cs` is the only scheduled extraction, and this work does not trigger it.
- **Off by default.** With no OTLP endpoint configured (use the standard `OTEL_EXPORTER_OTLP_ENDPOINT` and
  `OTEL_*` variables rather than inventing new ones), the servers start, log and behave as today, with no
  exporter retrying in the background.
- **The log file stays the primary diagnostic surface.** Don't remove or reshape the compact line format or
  the event names the skill documents; add trace and span ids to it only if that keeps lines readable.
- `install` writes no OTel settings into a repository's config.
- This repository is public: no organization names, people, org URLs, or the laptop's host name or IP in code,
  tests, docs or commits.
- Log any tooling surprise to `~/.claude/papercuts.md`.

## Steps

1. Audit. Read both `Logging.cs` files, both `Program.cs` files, the `Run` wrappers, `docs/observability.md`
   and the `mcp-log-diagnostics` skill. List what a failing tool call and a slow tool call leave behind today, and
   write the gaps down before changing code.
2. Write the tests first, in both test projects: a tool call through the `Run` wrapper produces one span with the
   tool name and `req=N`; an outbound request produces a child span and a duration measurement; with content
   logging off, no attribute carries user-authored text; no attribute or header carries a token; with no endpoint
   configured, nothing is exported.
3. Add the instrumentation to both servers: an `ActivitySource` and a `Meter` per server, a span and duration
   histogram per tool call in `Run`, HTTP client instrumentation (or a handler) for Graph and Azure DevOps calls
   with endpoint-level timings and status, OTLP export of traces, metrics and logs when configured. Prefer the
   official `OpenTelemetry.*` packages over hand-rolled exporters.
4. Put the trace id on the log lines and in the error text next to `req=N` if it costs no readability, so a log
   line or an MCP error leads to the Jaeger trace.
5. Update `docs/observability.md` and the `mcp-log-diagnostics` skill: the variables that turn export on, the
   span and metric names, and how to go from a `req=N` to a trace.
6. Verify against the live stack (below).

## Verify

- `dotnet build -warnaserror` and `dotnet test` pass.
- With the OTLP endpoint pointed at the user's collector (per `~/.claude/dispatch-setup.md`), run
  `dotnet run --project src/TeamsMcp -- call get_current_user` and
  `dotnet run --project src/AzureDevOpsMcp -- call list_projects`, then confirm in Jaeger a trace per call with
  the outbound HTTP spans under it, in Grafana the tool and HTTP duration metrics, and in Loki the log records
  with matching trace ids. Use read tools only.
- With content logging off, search the exported spans and logs for a known message body or search term and
  find nothing; search for `Authorization` and `Bearer` and find nothing.
- Run each server as a stdio MCP server with export on and confirm an `initialize` and a `tools/list` still
  complete, so nothing reached stdout.
- With no endpoint set, confirm startup and `selftest` behave as before.

## Done when

Both servers export traces, metrics and logs over OTLP when configured, the data has been seen arriving in
Jaeger, Grafana and Loki, the docs and skill describe it, and the work is landed on `main`. This handoff is
retired as completed through `dispatch doc close`, committed where the work lands. When you are done, run
/dispatch:wrap-up.
