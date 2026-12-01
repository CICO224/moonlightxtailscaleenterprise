# Moonlight x Tailscale Enterprise

**One-click "wake my office PC and stream it" for small teams**, built on [Moonlight](https://moonlight-stream.org), [Sunshine](https://app.lizardbyte.dev/Sunshine/) and [Tailscale](https://tailscale.com), and hardened for company use.

[![CI](../../actions/workflows/ci.yml/badge.svg)](../../actions/workflows/ci.yml)

> The hardened, company-ready edition of my personal tool [MoonlightxTailscale](https://github.com/CICO224/moonlightxtailscale).
> The design changes came out of a security review of that tool; see [SECURITY.md](SECURITY.md).

## The problem

Working from home on an office workstation (for 3D, video, or anything a laptop can't run) means the PC has to be **on**, and **reachable**, and then you still have to start the stream. Wake-on-LAN doesn't cross the internet, VPN-ing into the office network is too broad, and asking someone in the office to press the power button doesn't scale.

## The solution

```
Employee laptop ──company tailnet (SSO + access rules)──▶ Office PC (Sunshine) ◀─ Moonlight stream
        │                                                        ▲
        └──ssh "wake OFFICE-PC-1" (locked-down key)──▶ Wake relay ┘ Wake-on-LAN
                                                      (Raspberry Pi in the office)
```

- **One click:** if the PC is on, Moonlight starts streaming. If it's off, the app asks the relay to wake it, waits for Sunshine to answer, then starts the stream.
- **Least privilege:** each device has its own wake key, and on the relay that key can only run `wake <its PCs>`: no shell, no forwarding. Tailscale access rules limit each person to their own PC.
- **Centrally managed:** an admin drops a `company.json` into `%ProgramData%`, and employees pick their PC from the company list. They can't change the relay or the PCs.
- **Native Windows 11 app:** Fluent design, light and dark mode, tray icon, start with Windows. About **10 MB** of memory in the tray (the window is destroyed when you close it).

## Features

| | |
| --- | --- |
| **Status dashboard** | Tailscale connection, wake relay status, and each PC's state (online / waking / Sunshine not ready / offline). |
| **Wake & stream** | Wake through the relay, poll every 3s, start `Moonlight.exe stream "<PC>" "<App>"` as soon as Sunshine is up. Times out with a clear message. |
| **Access requests** | *Create key* → *Request access…* produces the exact `authorized_keys` line for the admin, scoped to the user's PCs. |
| **Diagnostics** | Per-PC *Test network* (tailscale ping + Sunshine ports), *Test* relay access, and clear error messages (not allowed / unknown PC / key rejected / unreachable). |
| **Self-installing** | `Install.cmd` → per-user install with Start Menu and Desktop shortcuts and an *Apps & features* entry. No admin rights, no PowerShell. |

## Quick start

### Employees
1. Install **Tailscale** (sign in with your work account) and **Moonlight**, then pair Moonlight with your office PC.
2. Download the latest release zip, check it (`Get-FileHash` against `SHA256SUMS.txt`), extract it, and run **`Install.cmd`**.
3. In the app: **Add PC** → pick your PC, then **Settings › Wake key › Create key** → **Request access…** and send the line to your admin.
4. Once the admin has added it, click **Test** next to *Wake relay*. After that, one click wakes and streams.

### Admins
1. Set up the relay: [relay/README.md](relay/README.md) (about 15 minutes on a Raspberry Pi).
2. Write `company.json` from [docs/company.example.json](docs/company.example.json) and copy it to `C:\ProgramData\MoonlightTailscaleEnterprise\` on each laptop (or push it with Intune or Group Policy).
3. Apply an access policy like [relay/tailscale-acl.example.hujson](relay/tailscale-acl.example.hujson).
4. For each access request: check the PCs listed, then paste the line into the relay's `authorized_keys`.

Without a `company.json`, the app runs in **personal mode**: users add their own PCs and relay under *Settings*.

## Security

The full threat model, mitigations and accepted risks are in **[SECURITY.md](SECURITY.md)**. In short:

- Nothing from config ever reaches a shell. Every value is checked against a strict pattern and passed to `ssh.exe` / `Moonlight.exe` as separate arguments.
- `ssh -F none` plus a dedicated key, batch mode, no forwarding, and an optionally **pinned relay host key**.
- The relay script accepts only `wake <id>` or `ping`, enforces a per-key allow list, and logs every request to syslog.
- No DLLs unpacked to `%TEMP%`, no execution-policy bypass, no admin rights, no telemetry.
- CI pins GitHub Actions to commit SHAs. Releases ship SHA-256 checksums.

## Building from source

Requires the .NET 10 SDK.

```powershell
dotnet test MoonlightTailscaleEnterprise.slnx        # 65 unit tests
sh relay/test-mxt-wake.sh                            # 20 relay script tests (Git Bash / Linux)
powershell -File .\package.ps1                       # → artifacts\MoonlightTailscaleEnterprise-x64.zip + .sha256
powershell -File .\install.ps1                       # build and install on this PC
```

Releases: push a tag like `v1.0.0`. The workflow runs the tests, builds x64 and arm64 zips, and publishes them with `SHA256SUMS.txt`.

## Project layout

```
src/MoonlightTailscaleEnterprise/
  AppController.cs     status polling, wake/stream flow (keeps running while in the tray)
  WakeClient (Services.cs)  hardened ssh invocation, dedicated key, result classification
  Validation.cs        strict checks for every value that reaches a command line
  Config.cs            user config + company config → effective config
  Installer.cs         per-user --install / --uninstall (shortcuts, Apps & features)
  MainWindow.xaml(.cs) Windows 11 Fluent UI (created when opened, destroyed when closed)
tests/                 xUnit tests (validation, ssh args, Tailscale parsing, config merge)
relay/                 mxt-wake script, tests, setup guide, sample pcs.conf and access policy
docs/                  company.example.json
.github/workflows/     CI (build, test, shellcheck) and release (checksummed zips)
```

## Tech

C# / .NET 10, WPF with the Windows 11 Fluent theme, xUnit, POSIX sh, OpenSSH, Tailscale, GitHub Actions.

## License

[MIT](LICENSE). Moonlight, Sunshine and Tailscale are separate projects under their own licenses; this app only launches them.
