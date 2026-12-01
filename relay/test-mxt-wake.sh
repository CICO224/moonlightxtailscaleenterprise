#!/bin/sh
# Tests for mxt-wake. Uses a fake `wakeonlan` and `logger`, so it runs anywhere with a POSIX shell.
#   sh relay/test-mxt-wake.sh
set -u

HERE="$(cd "$(dirname "$0")" && pwd)"
SCRIPT="$HERE/mxt-wake"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

mkdir -p "$TMP/bin"
cat > "$TMP/bin/wakeonlan" <<'EOF'
#!/bin/sh
echo "$@" >> "$WOL_LOG"
EOF
cat > "$TMP/bin/logger" <<'EOF'
#!/bin/sh
shift 2; [ "$1" = "--" ] && shift; echo "$*" >> "$SYSLOG"
EOF
chmod +x "$TMP/bin/wakeonlan" "$TMP/bin/logger"

cat > "$TMP/pcs.conf" <<'EOF'
# comment line
PC-1   AA-BB-CC-DD-EE-01
PC-2   aa:bb:cc:dd:ee:02   192.168.1.255
BADMAC zz-bb-cc-dd-ee-03
BADBC  AA-BB-CC-DD-EE-04   not-an-ip
EOF

export PATH="$TMP/bin:$PATH" MXT_WAKE_CONF="$TMP/pcs.conf" WOL_LOG="$TMP/wol.log" SYSLOG="$TMP/syslog" SSH_CLIENT="100.64.0.5 51000 22"

pass=0; fail=0
# check <name> <expected-exit> <request> <allowed ids...>
check() {
    name="$1"; want="$2"; req="$3"; shift 3
    : > "$WOL_LOG"
    SSH_ORIGINAL_COMMAND="$req" sh "$SCRIPT" "$@" >/dev/null 2>&1
    got=$?
    if [ "$got" -eq "$want" ]; then pass=$((pass + 1)); else fail=$((fail + 1)); echo "FAIL: $name (exit $got, wanted $want)"; fi
}
expect_wol() {
    name="$1"; want="$2"
    if [ "$(cat "$WOL_LOG")" = "$want" ]; then pass=$((pass + 1)); else fail=$((fail + 1)); echo "FAIL: $name (sent '$(cat "$WOL_LOG")', wanted '$want')"; fi
}
expect_no_wol() {
    if [ -s "$WOL_LOG" ]; then fail=$((fail + 1)); echo "FAIL: $1 (a packet was sent)"; else pass=$((pass + 1)); fi
}

check "allowed wake"              0 "wake PC-1" PC-1
expect_wol "MAC normalised to colons" "AA:BB:CC:DD:EE:01"
check "allowed wake w/ broadcast" 0 "wake PC-2" PC-1 PC-2
expect_wol "broadcast passed"         "-i 192.168.1.255 aa:bb:cc:dd:ee:02"
check "ping"                      0 "ping" PC-1
check "not in allow list"         3 "wake PC-2" PC-1
expect_no_wol "not allowed sends nothing"
check "no allow list"             3 "wake PC-1"
check "unknown pc"                4 "wake PC-9" PC-9
check "empty request (shell)"     2 "" PC-1
check "arbitrary command"         2 "cat /etc/passwd" PC-1
check "injection in id"           2 "wake PC-1;id" PC-1
check "injection via space"       2 "wake PC-1 extra" PC-1
check "option-like id"            2 "wake -x" PC-1
# shellcheck disable=SC2016 # the literal "$(id)" is the point of this test
check "bad allow list entry"      5 "wake PC-1" 'PC-1$(id)'
check "bad MAC in config"         5 "wake BADMAC" BADMAC
check "bad broadcast in config"   5 "wake BADBC" BADBC
expect_no_wol "bad config sends nothing"
check "comment line isn't a PC"   2 "wake #" PC-1

if grep -q "WAKE from=100.64.0.5 id=PC-1" "$SYSLOG" && grep -q "DENY from=100.64.0.5 id=PC-2 reason=not-allowed" "$SYSLOG"; then
    pass=$((pass + 1))
else
    fail=$((fail + 1)); echo "FAIL: audit log entries missing"
fi

echo "mxt-wake tests: $pass passed, $fail failed"
[ "$fail" -eq 0 ]
