# Check the MCP tool annotations against what each tool does

## Goal

Make every tool's annotations in both servers, and in the plugin's own registered tool, tell the client
the truth about what the tool does: whether it changes anything, whether that change replaces or removes
something, whether calling it twice is the same as once, and whether it reaches outside the machine. Then
make the tests fail on a wrong hint, not only on a missing one.

The hints are `readOnlyHint`, `destructiveHint`, `idempotentHint` and `openWorldHint` (set in C# as
`ReadOnly`, `Destructive`, `Idempotent` and `OpenWorld` on `[McpServerTool]`). The spec's defaults when a
hint is absent are `readOnly` false, `destructive` true, `idempotent` false and `openWorld` true, and the
last three mean something only when `readOnly` is false.

## Why

The user wants Claude to be able to tell, from the tool list alone, which calls are safe to make freely,
which are safe to retry, and which need care. Claude Code reads these hints. The plan-mode block,
`deny-mcp-write-tools-in-plan-mode`, waits for this handoff: it needs to know how Claude Code treats
`readOnlyHint` in plan mode, and which tools are marked read-only but can still write.

Most of this exists already. `docs/tool-contract.md` ("Every tool declares whether it changes anything")
sets the rule: read tools set `ReadOnly = true`, write tools set `Destructive` and `Idempotent`, only true
hints are set, `OpenWorld` stays unset because the default `true` is right. `ToolListingTests` fails a tool
that sets neither. What isn't checked is whether each hint is right. These look doubtful:

- **`download_message_images`** is `ReadOnly = true` but writes image files into a local directory it
  creates. The spec's `readOnlyHint` means the tool doesn't change its environment.
- **`ado_api_request`** is `ReadOnly = true` but sends POST, PATCH and DELETE when `ADO_MCP_ALLOW_WRITE`
  is true. The root `CLAUDE.md` and `docs/azure-devops-server.md` say this is deliberate. With the gate open,
  a client that trusts the annotation won't ask before a write.
- **`react_to_chat_message`, `react_to_channel_message`** are `Destructive = false, Idempotent = true`, but
  `remove=true` deletes the user's reaction.
- **`update_work_item`** is `Idempotent = false`. Setting the same fields to the same values twice may
  leave the item the same, unless the call also adds a comment or history entry. The code decides.
- **`send_chat_messages`** (the batch send) isn't in `tool-contract.md`'s table. Neither are the two
  react tools.
- **`show_drafts`**, registered by `plugin/hooks/drafts.tsx` through `$.tool.register`, sets no
  annotations. Pressing Send in its pane posts to Teams, but the call itself only opens the pane.

## Files

- `src/AzureDevOpsMcp/AdoTools.cs`, `src/TeamsMcp/TeamsTools.cs`: every `[McpServerTool(...)]` attribute
- `src/AzureDevOpsMcp/ToolListing.cs`, `src/TeamsMcp/ToolListing.cs`: how `tools/list` is shaped
- `tests/AzureDevOpsMcp.Tests/ToolListingTests.cs`, `tests/TeamsMcp.Tests/ToolListingTests.cs`
- `docs/tool-contract.md` (the annotation section and its checklist), `docs/azure-devops-server.md`,
  `docs/teams-server.md`, the root `CLAUDE.md` (the `ado_api_request` paragraph)
- `plugin/hooks/drafts.tsx`, `plugin/types/index.d.ts`: whether `$.tool.register` takes annotations
- `docs/handoffs/deny-mcp-write-tools-in-plan-mode.handoff.md`: the plan-mode hook, which runs after this

## Constraints

- **The rule in `docs/tool-contract.md` holds.** `destructiveHint` means the tool may replace or remove
  something that already exists, as the MCP spec defines it. Additive writes (sends, creates, comments,
  pipeline runs) stay `Destructive = false`, and are not marked destructive just because they write. The
  plan-mode hook denies by tool name and never reads hints, so it doesn't need them marked that way.
- **This handoff owns every tool's hints.** The plan-mode hook changes none of them. It waits for this one.
- Keep the env-var gates (`ADO_MCP_ALLOW_WRITE`, `ADO_MCP_ALLOW_APPROVE`, `TEAMS_MCP_ALLOW_SEND`) and each
  write tool's `[Description]` naming its gate exactly as they are. The hint is for the client, the
  description for the model, the gate for safety. A hint never replaces a gate.
- Tool names and parameters don't change. Splitting `ado_api_request` into a read tool and a write tool is a
  breaking change: propose it, don't do it.
- Set only hints that are true, as `tool-contract.md` says. Leave `OpenWorld` unset unless a tool really
  stays local.
- This repository is public: no organization names, people or org URLs in code, tests, docs or commits.
- Test without sending anything to anyone, and without writing to a real organization.

## Steps

1. Confirm how Claude Code uses each hint (claude-code-guide agent or the Claude Code docs): what
   `readOnlyHint` changes for permission prompts and plan mode, whether `destructiveHint` or
   `idempotentHint` change anything, and how an absent hint is read. Write the answer at the top of the
   annotation section in `tool-contract.md`. It decides how much the doubtful cases matter.
2. Check that the SDK (`ModelContextProtocol` 2.0.0) sends the hints as set: list tools from each server
   and read the `annotations` object of one read tool and one write tool.
3. Write the expected hints for every tool as a table in the two `ToolListingTests` files, and assert each
   tool's annotations equal its row exactly. A new tool with no row fails. Run it red against today's hints
   for the cases you're about to change.
4. Decide each doubtful case above from the code and the spec, and change the attributes. For
   `ado_api_request` and `download_message_images`, write both options with their effect on Claude Code (from
   step 1) and pick one. If the right answer needs the tool split, leave the hint, say so, and stop there.
5. Find out whether `$.tool.register` accepts annotations at all (`plugin/types/index.d.ts`, and the
   plugin-authoring skill). If it does, annotate `show_drafts`. If it doesn't, say so in the report.
6. Update `tool-contract.md`'s table to match every tool, including `send_chat_messages` and the react
   tools, and the server docs and root `CLAUDE.md` wherever they state a hint.
7. For the plan-mode hook that follows, write in `tool-contract.md`'s annotation section what Claude Code
   does with a tool that isn't marked read-only while in plan mode, and list each tool that is marked
   read-only and can still change something (with its gate, if it has one).

## Verify

- `dotnet build -warnaserror` and `dotnet test` pass, and the new table assertion fails when any one
  hint is flipped (try one by hand, then put it back).
- A `tools/list` from each built server shows the annotations the table says.
- `tool-contract.md`, `azure-devops-server.md`, `teams-server.md` and `CLAUDE.md` agree with the code on
  every hint they mention.

## Done when

The attribute changes, the table tests and the doc updates are committed on `main`, the report lists each
hint that changed and why, and any proposal (such as splitting `ado_api_request`) is written down for the
user. This handoff is retired as completed through `dispatch doc close`, in the same place.
