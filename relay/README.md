# Wake relay setup

The relay is a small, always-on Linux device on the **same network as the office PCs**, for example a Raspberry Pi, an old mini-PC or a small VM. Employees' laptops ask it over Tailscale to send a Wake-on-LAN packet, because a laptop at home can't reach a switched-off PC's network directly.

Each employee's device has its own **wake key**. On the relay, that key is locked to a single command (`mxt-wake`) and a list of PCs, so it can't open a shell, forward ports, or wake anyone else's PC.

```
laptop ──ssh "wake OFFICE-PC-1"──▶ relay: authorized_keys → restrict,command="mxt-wake OFFICE-PC-1"
                                            └─ checks the allow list → wakeonlan <MAC> → syslog
```

## 1. Prepare the device (Raspberry Pi OS / Debian / Ubuntu)

```sh
sudo apt update && sudo apt install -y openssh-server wakeonlan
curl -fsSL https://tailscale.com/install.sh | sh
sudo tailscale up --ssh=false            # sign in with the company account
sudo tailscale set --advertise-tags=tag:wake-relay   # optional, if you use tags in your access policy
```

The relay must be wired (or on Wi-Fi) on the **same LAN/VLAN** as the PCs, so the broadcast reaches them.

## 2. Install the script and the PC list

```sh
sudo install -m 0755 mxt-wake /usr/local/bin/mxt-wake
sudo install -d -m 0755 /etc/mxt-wake
sudo install -m 0644 pcs.conf.example /etc/mxt-wake/pcs.conf
sudo nano /etc/mxt-wake/pcs.conf        # one line per PC: <wake-id> <MAC> [broadcast]
```

Each wake ID must match the **Wake ID** of that PC in the app (or in `company.json`).

## 3. Create a dedicated account with no password

```sh
sudo adduser --disabled-password --gecos "Wake relay" mxt
sudo install -d -m 0700 -o mxt -g mxt /home/mxt/.ssh
sudo install -m 0600 -o mxt -g mxt /dev/null /home/mxt/.ssh/authorized_keys
```

## 4. Lock down sshd for that account

Add to `/etc/ssh/sshd_config` (or a file in `/etc/ssh/sshd_config.d/`):

```
Match User mxt
    PasswordAuthentication no
    KbdInteractiveAuthentication no
    AuthenticationMethods publickey
    AllowTcpForwarding no
    AllowStreamLocalForwarding no
    AllowAgentForwarding no
    X11Forwarding no
    PermitTunnel no
    PermitTTY no
    ForceCommand /usr/local/bin/mxt-wake
```

`ForceCommand` here is a safety net. The per-key `command="..."` in `authorized_keys` overrides it, and if a key line ever lacks one, the script refuses because it has no allow list. Then run `sudo systemctl reload ssh`.

## 5. Give someone access

1. The employee opens the app, **Settings › Wake key › Create key**, adds their PC, and clicks **Request access…**. They send you the line it shows, which looks like this:
   ```
   restrict,command="/usr/local/bin/mxt-wake OFFICE-PC-1" ssh-ed25519 AAAA... mxt-wake alice@LAPTOP-7
   ```
2. Check that the wake IDs are the PCs this person should wake, then append the line:
   ```sh
   sudo -u mxt tee -a /home/mxt/.ssh/authorized_keys
   ```
3. They click **Test** next to *Wake relay* in the app, which should say the relay accepted their key.

To **revoke** a device, delete its line from `authorized_keys`. Nothing else needs changing.

## 6. Tell the app about the relay

- **Company mode:** put the relay in `company.json` (see `docs/company.example.json`), ideally with its host key:
  `cat /etc/ssh/ssh_host_ed25519_key.pub` → `"hostKey": "ssh-ed25519 AAAA..."`.
- **Personal mode:** each user enters it under **Settings › Wake relay**.

## Audit log

Every request is logged to syslog with the tag `mxt-wake`:

```sh
journalctl -t mxt-wake --since today
# mxt-wake: WAKE from=100.64.0.5 id=OFFICE-PC-1 mac=AA:BB:CC:DD:EE:01
# mxt-wake: DENY from=100.64.0.9 id=OFFICE-PC-2 reason=not-allowed
```

The `from=` address is the requester's Tailscale IP. Look it up in the Tailscale admin console to see which device and user it was.

## Tailscale access policy

See `tailscale-acl.example.hujson`. Employees should only be able to reach the relay's SSH port and their own PC's Moonlight/Sunshine ports.

## Testing the script

```sh
sh test-mxt-wake.sh     # 20 checks with a fake wakeonlan; runs in CI too
```
