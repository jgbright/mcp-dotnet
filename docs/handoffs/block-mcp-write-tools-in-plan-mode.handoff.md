# Block MCP write tools in plan mode

## Goal

While a Claude Code session is in plan mode, deny the write tools of this plugin's Teams and Azure DevOps
servers, and the claude.ai Microsoft 365 connector's send and write tools, so planning can never post, file or
deploy anything. Outside plan mode nothing changes.

## Why

The user asked for it directly. Today the only mechanical gates are the servers' startup variables,
`ADO_MCP_ALLOW_WRITE`, `ADO_MCP_ALLOW_APPROVE` and `TEAMS_MCP_ALLOW_SEND`. They are fixed for the server's
lifetime and know nothing about plan mode, and plan mode's read-only rule is only an instruction to the model.
This adds a mode-aware layer on top. The variables stay as the backstop.

## Files

- `plugin/hooks/hooks.json`, `plugin/hooks/register.tsx`: the plugin already ships hooks as a module
  (`{ "modules": [...] }`); `register` wires the Teams send gate and the drafts pane.
- `plugin/hooks/gate.ts`, `plugin/hooks/gate.test.ts`: the existing `on('tool.call', …)` gate that returns
  `{ deny }`. It is the pattern to follow, and its tests are the pattern for the new ones.
- `plugin/types/index.d.ts`: the module API types. Check whether the `tool.call` event exposes the permission
  mode.
- `plugin/.claude-plugin/plugin.json`: plugin version, bumped for the release.
- `src/TeamsMcp/TeamsTools.cs`, `src/AzureDevOpsMcp/AdoTools.cs`: the tools already carry
  `ReadOnly` / `Destructive` annotations (57 between them), and `tests/` covers them.
- `~/.claude/settings.json` (user scope, outside the repo): the hook for the Microsoft 365 connector.

## Constraints

- Don't loosen or remove the env-var gates.
- Don't change the approval rules for Teams drafts (the send gate) or for ADO filing.
- Touch no repository but this one. The one file outside it is the user settings file in step 3.
- This repository is public: no organization names, people, or org URLs in code, tests, docs or commits.
- Log any tooling surprise to `~/.claude/papercuts.md`.

## Steps

1. Confirm the hook contract first, with the claude-code-guide agent or the Claude Code hooks docs:
   - that PreToolUse hook input carries `permission_mode`, and its value in plan mode;
   - the JSON a PreToolUse hook returns to deny a call with a reason;
   - how a plugin ships a hook, and whether this plugin's module API (`on('tool.call')`) sees the mode, or a
     `PreToolUse` command hook is needed beside the module. The plugin-authoring skill covers modules.

   If `permission_mode` isn't in the input, stop and report what is available instead.
2. Add the hook to this plugin. In plan mode it denies:
   - `mcp__plugin_mcp-dotnet_teams__(send_.*|react_.*)`
   - `mcp__plugin_mcp-dotnet_ado__(create_.*|update_.*|add_.*|run_pipeline|deploy_release|approve_release)`
   - `mcp__plugin_mcp-dotnet_ado__ado_api_request` when its method isn't GET (treat HEAD the way the server's
     own gate does, and decide what a missing method means)

   The reason says the tool is disabled in plan mode, so the model reports it and doesn't retry. Outside plan
   mode it allows everything, and the normal permission prompts and env-var gates apply. It must not depend on
   the `sendGate` option, which only turns off the Teams send gate.
3. Cover the claude.ai Microsoft 365 connector with a user-scope hook in `~/.claude/settings.json`, since this
   plugin doesn't own it. It covers `outlook_send_*`, `outlook_create_*`, `outlook_update_*`,
   `outlook_delete_*`, `outlook_forward_mail`, `outlook_trash_*` and the `sharepoint_*` write tools (not
   `sharepoint_search` or `sharepoint_folder_search`). The connector's tool names are
   `mcp__claude_ai_Microsoft_365__<tool>`. Edit the file with the update-config skill.
4. Check the tool annotations. Confirm every read tool has `readOnlyHint: true` and every write tool listed in
   step 2 has `destructiveHint: true` with `readOnlyHint: false`, in both servers and in anything the plugin
   registers through `$.tool.register`. Fix only what is missing. `ado_api_request` stays `ReadOnly` on
   purpose (see the root `CLAUDE.md`).
5. Test without sending anything to anyone:
   - feed the hook sample PreToolUse input for each matched tool, in plan mode and outside it, and check deny
     against allow, as a test beside `gate.test.ts`;
   - check an unmatched read tool, such as `read_chat_messages` or `get_work_item`, passes in both modes;
   - in a live session in plan mode, call `send_chat_message` aimed at the user's self chat (`chat: "self"`) and
     confirm the hook denies it before it reaches the server (the server log shows no call).

   Never test an allow path with a real send to another person.
6. Commit with a plain imperative title.

## Verify

- `dotnet build -warnaserror` and `dotnet test` pass, and the plugin's hook tests pass.
- The live plan-mode self-chat send is denied with the plan-mode reason.

## Done when

The hook is committed in this repository and the user settings hook is in place, and the report says which
tools are blocked, how to publish the plugin update (version bump, marketplace), and what the hook can't cover:
for instance tools reached outside Claude Code, other MCP servers' write tools, `ado_api_request` writes
whose method can't be read, and sessions that leave plan mode. When you are done, run /dispatch:wrap-up.
