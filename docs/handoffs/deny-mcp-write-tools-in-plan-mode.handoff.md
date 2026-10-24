# Deny MCP write tools in plan mode

after: check-the-mcp-tool-annotations-against-what

## Goal

While a Claude Code session is in plan mode, deny the write tools of this plugin's Teams and Azure DevOps
servers, so planning can never post, file or deploy anything through them. Outside plan mode nothing changes.
No other MCP server or connector is in scope.

This handoff is the hook only. It changes no tool's annotations: `check-the-mcp-tool-annotations-against-what`
owns those and runs first.

## Why

The user asked for it directly. Today the only mechanical gates are the servers' startup variables,
`ADO_MCP_ALLOW_WRITE`, `ADO_MCP_ALLOW_APPROVE` and `TEAMS_MCP_ALLOW_SEND`. They are fixed for the server's
lifetime and know nothing about plan mode, and plan mode's read-only rule is only an instruction to the model.
This adds a mode-aware layer on top. The variables stay as the backstop.

It waits for the annotations work because that work finds out how Claude Code treats `readOnlyHint` in plan
mode and settles the tools whose hints don't match what they do. If Claude Code already holds back tools that
aren't marked read-only, the hook still matters most for the tools that are marked read-only and can still
write, such as `ado_api_request`. Read what that session decided before choosing the deny list.

The hook matches tools by name and, for `ado_api_request`, by method. It never reads a tool's hints, so it
holds whatever they say. That is also why write tools don't need `destructiveHint: true` for this: the rule in
`docs/tool-contract.md` stands, and sends, creates and comments stay `Destructive = false` because they add
and change nothing that was already there.

## Files

- `docs/tool-contract.md`, the annotation section: what the annotations session found about Claude Code and
  plan mode, and the hints as they now stand
- `plugin/hooks/hooks.json`, `plugin/hooks/register.tsx`: the plugin already ships hooks as a module
  (`{ "modules": [...] }`); `register` wires the Teams send gate and the drafts pane
- `plugin/hooks/gate.ts`, `plugin/hooks/gate.test.ts`: the existing `on('tool.call', …)` gate that returns
  `{ deny }`. It is the pattern to follow, and its tests are the pattern for the new ones
- `plugin/hooks/drafts.tsx`: `show_drafts`, which only opens the drafts pane
- `plugin/types/index.d.ts`: the module API types. Check whether the `tool.call` event exposes the permission
  mode
- `plugin/.claude-plugin/plugin.json`: plugin version, bumped for the release
- `src/TeamsMcp/TeamsTools.cs`, `src/AzureDevOpsMcp/AdoTools.cs`: the tool names, and `ado_api_request`'s
  method parameter and its own read check

## Constraints

- **Change no tool's annotations** (`ReadOnly`, `Destructive`, `Idempotent`, `OpenWorld`) and no tool's
  registration. If the hook's work shows a hint is wrong, write it in the report as a follow-up for the
  annotations rule in `docs/tool-contract.md`.
- Don't loosen or remove the env-var gates.
- Don't change the approval rules for Teams drafts (the send gate) or for ADO filing.
- Touch nothing outside this repository: no user settings hook, no other server or connector.
- This repository is public: no organization names, people, or org URLs in code, tests, docs or commits.
- Log any tooling surprise to `~/.claude/papercuts.md`.

## Steps

1. Read what the annotations session settled: the top of the annotation section in `docs/tool-contract.md`
   (how Claude Code reads each hint, plan mode included), and its decisions on `ado_api_request`,
   `download_message_images` and the react tools.
2. Confirm the hook contract, with the claude-code-guide agent or the Claude Code hooks docs:
   - that PreToolUse hook input carries `permission_mode`, and its value in plan mode;
   - the JSON a PreToolUse hook returns to deny a call with a reason;
   - how a plugin ships a hook, and whether this plugin's module API (`on('tool.call')`) sees the mode, or a
     `PreToolUse` command hook is needed beside the module. The plugin-authoring skill covers modules.

   If `permission_mode` isn't in the input, stop and report what is available instead.
3. Add the hook to this plugin. In plan mode it denies:
   - `mcp__plugin_mcp-dotnet_teams__(send_.*|react_.*)`, the react tools with or without `remove`
   - `mcp__plugin_mcp-dotnet_ado__(create_.*|update_.*|add_.*|run_pipeline|deploy_release|approve_release)`
   - `mcp__plugin_mcp-dotnet_ado__ado_api_request` when its method isn't GET (treat HEAD the way the server's
     own gate does, and decide what a missing method means)
   - `download_message_images` only if the annotations session decided it counts as a write. It saves files
     on this machine and sends nothing.

   Leave `show_drafts` allowed: the call only opens the pane, and the send happens when the user presses Send.
   The reason says the tool is disabled in plan mode, so the model reports it and doesn't retry. Outside plan
   mode it allows everything, and the normal permission prompts and env-var gates apply. It must not depend on
   the `sendGate` option, which only turns off the Teams send gate.
4. Test without sending anything to anyone:
   - feed the hook sample PreToolUse input for each matched tool, in plan mode and outside it, and check deny
     against allow, as a test beside `gate.test.ts`;
   - check an unmatched read tool, such as `read_chat_messages` or `get_work_item`, and `show_drafts` pass in
     both modes;
   - in a live session in plan mode, call `send_chat_message` aimed at the user's self chat (`chat: "self"`) and
     confirm the hook denies it before it reaches the server (the server log shows no call).

   Never test an allow path with a real send to another person.
5. Commit with a plain imperative title.

## Verify

- `dotnet build -warnaserror` and `dotnet test` pass, and the plugin's hook tests pass.
- The live plan-mode self-chat send is denied with the plan-mode reason.
- `git diff` shows no change to any `[McpServerTool(...)]` attribute.

## Done when

The hook is committed on `main` in this repository, and the report says which tools are blocked, how to publish the plugin update (version bump, marketplace), and what the hook can't
cover: for instance tools reached outside Claude Code, other MCP servers' write tools, `ado_api_request` writes
whose method can't be read, and sessions that leave plan mode. This handoff is retired as completed through
`dispatch doc close`, committed where the work lands. When you are done, run /dispatch:wrap-up.
