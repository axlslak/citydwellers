# Operating City Dwellers without the original host

This is the first handover pass: identify dependencies before any bot logs in.
It is not yet a completed disaster-recovery procedure. Preserve a copy of the
working installation while these remaining dependencies are addressed.

## What must survive

Paths below are relative to the directory containing `CityDwellers.exe`,
regardless of the shell's working directory.

| Component | Why it matters |
| --- | --- |
| Complete build output | Copy the executable, its `.config`, DLLs, `GameData`, `NavMeshes` and `Buffers` together. Source alone is not the runtime. GameData is pinned and hash-verified. |
| `citydwellers.json` | AO accounts, service configuration and the SQL connection. Keep this file private. |
| Existing SQL database | Banking ledger, storage, pending operations, histories and other working state. Keep access to the existing server or restore a backup of the entire database on a replacement server. Copying the JSON does not copy this state. |
| `adminlist.json` | Manager administrators. If absent, current code seeds `Kavem` and `Doczy`; it does not recover the current list. |
| `banlist.json` | Current bans. If absent, startup creates an empty list. |
| `config/citybankers-bank-terminal.json` | Saved bank terminal. Missing means the built-in terminal is used. |
| `config/citybankers-phatz-policy.json` | Saved phatz acceptance rules. Missing means an empty policy is used. |
| `config/items-pairs.json` | Observed item-template pairs. Missing means no saved pairs. |
| `data/items.json` | Static item catalogue used for search and template facts. Its `.index-v1.bin` file can be rebuilt from this JSON. |

SQL does **not** contain the three `config/` files or the admin/ban lists in
this version. They must accompany a database restore. Old diagnostic JSON and
log files do not substitute for the current SQL database.

## Inspect a replacement installation

With the complete output and saved files in place, run:

```text
CityDwellers.exe check-handover
```

For Mono, prefix the command with `mono`. The check reads the configuration and
connects to its configured SQL server. It does not log into AO, create default
files, initialize/upgrade SQL, or write business state. It does not print
passwords, connection strings or raw exception messages.

The executable and its .NET dependencies must be loadable for the check to run.
It checks the main runtime files, pinned GameData hashes, optional configuration,
manager authority lists, the enabled buffer configuration/assets, SQL schema
and read access. For the current schema it reports several row counts to compare
with the source database. It does not prove that all backed-up rows were restored,
or test SQL write privileges, AO credentials or live bot behaviour.

| Exit code | Meaning |
| --- | --- |
| `0` | All implemented checks passed without notices; this is not a live-service certification. |
| `1` | A check failed. Repair the installation or database access before continuing. |
| `2` | No failed checks, but review notices: missing files would trigger defaults, an upgrade is pending, or a known dependency remains. |

An absent schema is an error for handover. Ordinary startup can create an empty
schema; doing so is **not** recovery of the existing bank. An empty current
schema also produces a notice. Supported older schemas are reported without
being upgraded; retain a backup and rerun the check after a deliberate upgrade.
Do not use a bag audit as a substitute for restoring lost ownership/history.

## Work still needed

1. Remove banker authority and recovery-alert dependencies on `Kavem`. These
   remain separate from the manager administrator list and are reported by the check.
2. Decide whether to consolidate the additional configuration into the shared
   JSON or provide a complete export/import operation that retains it.
3. Document and rehearse database backup/restore on a replacement machine,
   followed by a controlled handover with the previous host stopped. Never run
   both hosts against the same accounts/database during the handover.
4. Verify startup, recovery from interrupted operations and normal player service
   with the successor. The owner compiles and performs live AO testing.

## First patch verification

After compiling, run the check on a copy of the runtime and retain its output.
Compare local file hashes and SQL contents before/after to confirm no changes.
On that copy, try a missing configuration, a malformed admin list and a missing
GameData file; confirm clear errors/notices without AO logins or replacement files.
An empty **separate test database** should produce an error without creating tables.
Never remove files from the active installation to exercise these cases.
