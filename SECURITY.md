# Security

This document describes what Moonlight x Tailscale Enterprise does on a machine, the threats it was designed against, how each one is handled, and what risk remains. It started as a security review of the original personal app ([MoonlightxTailscale](https://github.com/CICO224/moonlightxtailscale)); every finding from that review is addressed below.

## What the app does

| Area | Behaviour |
| --- | --- |
| Privileges | Runs as the signed-in user. No admin rights, services, drivers or elevation. |
| Files | `%APPDATA%\MoonlightTailscaleEnterprise\config.json` (settings), `%LOCALAPPDATA%\MoonlightTailscaleEnterprise\` (wake key, known_hosts), `%LOCALAPPDATA%\Programs\MoonlightTailscaleEnterprise\` (program). Reads `%ProgramData%\MoonlightTailscaleEnterprise\company.json` if present. |
| Registry | Writes only under `HKCU`: the *Start with Windows* `Run` value and the *Apps & features* uninstall entry. Reads PC names and addresses from Moonlight's settings (`HKCU\Software\Moonlight Game Streaming Project`) and nothing else from there. |
| Network | Outbound only: a TCP connect to each PC's Sunshine port (47989) for status, and `ssh` to the wake relay. No listening sockets, telemetry or update checks. |
| Processes | Starts `tailscale.exe status/ping`, `ssh.exe`, `ssh-keygen.exe` (once) and `Moonlight.exe stream`, always with an argument list (never through a shell), and with values that are checked first. |

## Threat model

**Assets:** the office PCs (and what's on them), the relay, employees' devices, and the company tailnet.

**Out of scope:** a fully compromised laptop (malware running as the user can already do anything the user can), a compromised Tailscale control plane, and vulnerabilities in Moonlight, Sunshine, OpenSSH or Tailscale themselves (keep them updated).

### Findings and mitigations

| # | Threat | Mitigation | Where |
| --- | --- | --- | --- |
| 1 | **Command injection through settings.** The personal app ran a free-text wake command from `config.json`, so anything that could edit the file could make the next click run arbitrary commands. | No free-text commands. The wake target is a structured relay (host, port, user) plus a *wake ID*. Every value is checked against a strict pattern (no leading `-`, no shell characters) and passed to `ssh.exe` as separate arguments. Invalid entries in a hand-edited file are dropped on load. | `Validation.cs`, `WakeClient.BuildArgs`, `ConfigStore.ParseUser` |
| 2 | **ssh option / config abuse** (for example a `ProxyCommand` in `~/.ssh/config`, or a host value like `-oProxyCommand=…`). | `ssh -F none` (no user or system config is read), destination after `--`, `IdentitiesOnly`, `IdentityAgent=none`, `BatchMode`, password and keyboard-interactive auth disabled, `ClearAllForwardings`, no TTY. | `WakeClient.BuildArgs` |
| 3 | **An over-powerful SSH key.** The personal app reused `id_ed25519`, which could be a corporate key, and its key opened a full shell on the relay. | A dedicated per-device key used only for waking. The relay pins each key to `restrict,command="mxt-wake <allowed IDs>"`: no shell, forwarding, PTY or agent, and it can only wake the listed PCs. Revoke by deleting one line. | `WakeClient.CreateKeyAsync`, `relay/mxt-wake`, `relay/README.md` |
| 4 | **The relay script misused by a valid key** (asking for another person's PC, or injecting via the request). | The request must be exactly `wake <id>` or `ping`. The ID must match `[A-Za-z0-9_.-]` and be in that key's allow list, and the MAC and broadcast address are re-checked from the admin's `pcs.conf`. Denials are logged. Covered by 20 tests (`relay/test-mxt-wake.sh`) run in CI with shellcheck. | `relay/mxt-wake` |
| 5 | **A spoofed relay (man-in-the-middle).** | The traffic already runs inside Tailscale's encrypted, authenticated tunnel. In addition, admins can pin the relay's host key in `company.json`, which makes `StrictHostKeyChecking=yes` against the app's own `known_hosts`. Without a pinned key, the first connection is trusted (`accept-new`). | `RelayConfig.HostKey`, `WakeClient.PrepareKnownHosts` |
| 6 | **Employees changing the relay or PC list.** | With a company config in `%ProgramData%` (admin-writable only), the relay, PC catalog and optional Moonlight path come from there. Employees can only choose which catalog PCs appear in their list. | `ConfigStore.LoadCompany`, `EffectiveConfig` |
| 7 | **DLL loading from a user-writable temp folder.** Single-file .NET apps can unpack native DLLs to `%TEMP%\.net`, which allowlisting tools and EDR flag. | Native libraries ship as normal files next to the exe (`IncludeNativeLibrariesForSelfExtract=false`). Nothing is unpacked at runtime. | `package.ps1` |
| 8 | **Installer needing a PowerShell execution-policy bypass.** | The exe installs itself (`--install` / `--uninstall`). `Install.cmd` only runs the exe. The app itself never starts PowerShell. | `Installer.cs` |
| 9 | **Changing Tailscale settings** (the personal app could run `tailscale up`). | Removed. The app only reads status and opens the Tailscale app for the user. | `Tailscale` class |
| 10 | **Supply chain** (a moved action tag, a tampered download). | GitHub Actions pinned to full commit SHAs. Releases ship `SHA256SUMS.txt`. The workflow token is read-only, and only the publishing job (which runs no build code) can write. `TreatWarningsAsErrors` and deterministic builds. | `.github/workflows/*` |
| 11 | **Unrelated features on work machines** (TranslucentTB control). | Removed from this edition. | — |

## Residual risks (accepted)

- **The wake key has no passphrase.** It can't be used interactively, and the relay limits it to waking specific PCs, so a stolen copy can at most wake those PCs, which is low impact and visible in the relay log. Revoking it is one line. The file is readable only by the user, SYSTEM and Administrators.
- **Releases aren't code-signed.** Check the download against `SHA256SUMS.txt` (`Get-FileHash <zip>`). Companies with a signing certificate should sign the exe before distributing it.
- **The Moonlight stream itself.** Anyone who can use the employee's device can see and control the office PC while a stream is running. Use Sunshine's pairing PIN, Windows lock-screen policies, and decide whether personal devices may stream (data-loss prevention).
- **Trust on first use** when no host key is pinned (see #5).
- **A `company.json` next to the exe** is accepted as a convenience for small setups, but users can edit that location. Use `%ProgramData%` when the settings must be tamper-resistant.

## Recommended deployment

1. A company-owned tailnet with SSO, and access rules that limit each person to their own PC and the relay's SSH port (`relay/tailscale-acl.example.hujson`).
2. A relay set up per `relay/README.md`, with the host key pinned in `company.json`.
3. Sunshine on each PC with its web UI bound to localhost, PIN pairing, and its ports reachable only from the tailnet.
4. Moonlight, Tailscale, OpenSSH and this app kept up to date.

## Reporting a vulnerability

Please open a private security advisory on the repository's **Security** tab instead of a public issue.
