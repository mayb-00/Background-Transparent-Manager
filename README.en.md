# Background Transparent Manager (BTM)

> **Run desktop applications only when you need them.**  
> An application-level background lifecycle manager for Windows 11—preventing unwanted auto-starts at the source, preserving normal foreground and tray usage, cleaning up verified background leftovers after explicit exit, and supporting fully reversible configuration rollbacks.

[中文](./README.md) · [English](./README.en.md) · [Roadmap](./docs/roadmap.md) · [M1](./docs/m1.md) · [M2](./docs/m2.md) · [M3](./docs/m3.md)

**0.28 desktop preview · [Store routes](docs/store-routes.md) · [Dependency comparisons](docs/dependency-probe.md) · [Offline reference: startup, background activity and memory (Chinese)](docs/background-library.md) · [Execution engine and qualification criteria](docs/execution.md) · [Optional behavior review (read-only)](docs/optional-behavior.md) · [Post-use review and isolated acceptance](docs/after-use.md) · [Archived browser research](docs/optional-adapter.md) · [Local preferences, recovery checks and portable staging](docs/portable.md) · [Cross-app comparison](docs/cross-app.md) · [Exit and background work](docs/exit-work.md) · [Activation research](docs/activation.md) · [Component evidence](docs/component-evidence.md) · [Windows field lab and evidence levels](docs/field-lab.md) · [Field guide](docs/field-guide.md) · [Development SOP](docs/workflow.md)** — Opt-in single-card follow accelerates arrival checks and uses a pinned process exit notification when available. `--await-card` observes one external arrival without launching or terminating anything. No persistent watcher or shortcut replacement is installed. `--trace-cards` separates observed persistence, replacement, reappearance and parent relationships. Signed file metadata provides hints, not verified functional dependencies. Bounded sibling discovery suggests signed components for manual review. Evidence levels describe observation coverage, not authorization. Version-specific dossiers separate declared components, observed relationships and saved behavior. Single-card goals only change when sampling ends. F8 pauses read-only sampling; `--readiness` checks migration obligations without executing a repair.

**Design · [Folio design notes (Chinese)](docs/folio.md)** — The overview separates startup configuration, running components, observation, shortcut ownership and remembered choices. The public build can open a local inventory rule from the Start & Exit page and switch apps without overwriting the default rule. `--check-rule FILE` and `--compare-rules OLD NEW` review declarations offline without scanning installations or authorizing actions. Recent activity separates close requests from verified outcomes. Authorized builds can compare current settings with the recovery plan without writing anything. An opt-in prompt skip for the same verified pre-existing instances grants no cleanup permission. The new application center (`--center`, or `--center --example` for synthetic data) adds independent samples, local inventory cards, role-based resource trends and event timelines. In machine-bound builds only, a single explicit exit declaration can cover selected verified instances for a short window. External activation evidence is observational; it never transfers cleanup authority. See the [usage guide](docs/usage.md) and [36-item scope and limits](docs/first-five.md) (Chinese).

![Multi-app home (--home --example, fictional data)](./docs/images/home.png)

The new home screen groups registered apps and read-only inventory cards. The engraved leaf, side bud and branching roots index main, tray and background processes. Counts are snapshot data, not a risk indicator or authorization. `--follow` starts a bounded read-only observation of remembered selections and the built-in target, not a permanent watcher. Quiet mode is opt-in, bound to a verified startup context and leaves surviving components alone rather than silently forcing them closed. Knowledge cards can retain explicitly saved version-specific aggregate behavior counts, never an execution grant.

---

## Why BTM?

On Windows, disabling an app in *Startup Apps* often stops only `Run` registry entries—many desktop applications still launch or stay resident via **Task Scheduler**, **Windows Services (SCM)**, or **pre-warmers**.

BTM addresses this with a **declarative rule-driven, reversible lifecycle engine**:
- **Multi-source discovery & identity verification**: Inspects `Run` entries, scheduled tasks, Windows services, and running processes using installation paths, local Authenticode signatures, and version metadata.
- **Backup-first, reversible transactions**: Records pre-change snapshots and persistent transaction journals, reads back every applied change, rolls back in reverse order, and detects external config conflicts.
- **Least-privilege UI & UAC isolation**: Runs read-only inspection and session observation as a standard user; machine-level writes are isolated behind explicit UAC elevation.
- **Session-aware residual cleanup**: Distinguishes *minimize-to-tray* from *explicit exit*, verifies process signature, path, user/desktop session, start time, and direct parent, and asks for user confirmation before cleaning up known leftovers.
- **Open framework, private knowledge base**: The core engine, WinForms app, synthetic sample rules, and automated tests are open source; production app-specific rules live separately.

---

## Verified Progress

| Milestone | Scope | Status | Key Verification |
| :--- | :--- | :--- | :--- |
| **M1** | Read-only scanner & `--example` in-memory demo | ✅ Done | Distinguishes uninstalled, foreground/tray, background-only, and idle states |
| **M2** | Pre-write backup, journaled rollback, UAC isolation | ✅ Done | Verified across cold boots, scheduled windows, and cross-reboot restore |
| **M3 / H3.1** | On-demand launch, tray-exit detection, confirmed cleanup | ✅ Verified | Windows 11 desktop verification: enabled auto-start entries `2 → 0`; confirmed cleanup leaves `0` known residuals; survived scheduled trigger window, Fast Startup (`BootType=1`), and full reboot (`BootType=0`) with exact XML/service restoration |
| **M4** | Login lightweight guard & multi-app onboarding | 🚧 Planned | Pending rapid-reopen and update-pause re-verification |

---

## Quick Start

Requires **Windows 11 x64**, **.NET 10 SDK** (see [`global.json`](./global.json)), and **Python 3.10+** (standard library only).

```powershell
# Run C# and Python test suites
dotnet test BTM.slnx -c Release
python -m unittest discover -s tests -v

# Launch the safe in-memory synthetic demo (no local system reads/writes)
dotnet run --project src/BTM.App -- --example
```

## License

Framework source code is licensed under the [MIT License](./LICENSE).
