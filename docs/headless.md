# Headless And Portable Use

WinAirReceiver is an interactive Windows audio receiver. The supported unattended shape is an
interactive user session that starts the app automatically after logon. Do not run it as a Windows
Service: services run in Session 0 and cannot use the normal interactive WASAPI render endpoint.

## Portable Data Folder

Use `--config-dir` to keep settings, logs, fatal-error files, and diagnostics beside the executable:

```cmd
WinAirReceiver.Windows.exe --config-dir .\data
```

For source or console PoC runs:

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj -- --config-dir artifacts\dev-run
cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj -- --config-dir artifacts\poc-run
```

The tray host skips the first-run data-folder picker when `--config-dir` is supplied and writes
`settings.json` under that directory. The local file-receive folder is a separate setting; if you
want received uploads to stay portable too, change the receive folder to a directory beside the app.

## Auto-Start

Use one of these approaches:

- Startup folder shortcut: create a shortcut in `shell:startup` pointing to
  `WinAirReceiver.Windows.exe`, set **Start in** to the executable directory, and add
  `--config-dir .\data` if you want portable storage.
- Task Scheduler: create an **At log on** task for the target user. Use **Run only when user is
  logged on**, not service-style background execution. Set the action to start
  `WinAirReceiver.Windows.exe`; set **Start in** to the executable directory; add
  `--config-dir "<absolute-data-dir>"` when needed.

The app does not need to run elevated. If discovery diagnostics report a missing firewall rule, use
the tray repair action; only the repair command asks for elevation.

## Moving A Portable Copy

DPAPI-protected AirPlay passwords are tied to the Windows user and machine. After copying the app and
data folder to another machine or another Windows account, re-enter the AirPlay password.

External RAOP key overrides store the configured file path. If that path is not valid after a move,
clear or re-select the override to return to the built-in compatibility key.

Windows Firewall rules are also path-specific. If the portable executable moves and discovery stops
working, run diagnostics and repair the firewall rule for the new path.

## File Exchange Without WinForms Selection UI

`--config-dir` only relocates settings, logs, fatal-error files, and diagnostics. It is not a
headless file-selection or remote-control API.

The temporary File exchange workflow is wired through the Windows tray host and its WinForms
`OpenFileDialog`. Without that selection UI there is no supported way to select PC files for an
exchange, start/replace/stop a session, generate its direct URL or join code, or grant the
temporary page upload permission. Core, PoC, and other hosts without this UI must not accept an
arbitrary caller-supplied filesystem path.

The existing persistent raw `PUT /upload` receive path is separate and can be used only when the
local web service and file-upload settings are enabled. It writes to the configured Receive folder;
it does not provide temporary outbound file sharing. There is no supported command-line, URL, or
remote path API for choosing files on the Windows machine.
