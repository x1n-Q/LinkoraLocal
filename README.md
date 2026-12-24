# Linkora Connect

**Your local projects, online.**

Linkora Connect is the next version of **Linkora Local**: an open-source desktop
app for **Linux and Windows**. Choose a project folder, run it locally, and
publish it through a Linkora managed Cloudflare Tunnel without router port forwarding.

The existing Windows Store product remains [9N5RQR772P5P](https://apps.microsoft.com/detail/9N5RQR772P5P).
Version 0.2.1 is the cross-platform update; the listing changes name after the
publisher reserves **Linkora Connect** and submits the new Windows package.

## Choose your mode

**Simple** is the default: it shows running localhost web apps. Select an app,
confirm its local URL, then continue to Publish online. You can also enter a
loopback URL manually. This mode does not start a project process.

**Project runner** adds folder selection, a run-command picker, Run/Stop, and
project output. Change modes using the switch at the top; both share the same
account and publishing controls. Switching to Simple does not stop a running
project: a visible notice links back to its controls. Your mode preference is
remembered. Optional `--simple` and `--runner` arguments choose the launch mode.

## Run a project

1. Choose **Project runner → Choose folder**, or paste a folder path and click **Load folder**.
2. Select your project. Connect detects commands from these files:

   | Project | Detected file | Runtime needed |
   |---|---|---|
   | Node.js, Next.js, Vite and similar | `package.json` scripts | Node.js and npm |
   | ASP.NET Core | Web SDK `.csproj` in the selected folder | Matching .NET SDK |
   | Django | `manage.py` | Python 3 and project dependencies |
   | Laravel | `artisan` | PHP and project dependencies |
   | PHP | `index.php` | PHP |
   | Static website | `index.html` | Python 3 |

3. Review the command and local port, then press **Run project**.
4. Use **Open locally** to check the app. Project output appears under
   **Activity & settings**.
5. Choose **Publish online**, connect your Linkora account in the browser,
   and select or reserve a managed-tunnel hostname.
6. Press **Publish online**. The app checks public HTTPS readiness separately
   from whether the connector process has started.

Connect does not install dependencies, run a script on folder selection, or
run project commands automatically at login. Install dependencies using your
normal development tools first. Run executes the selected project's own code.
Choose projects you trust.

A dependency-free Node example is included in [`samples/hello-linkora`](samples/hello-linkora).
Choose that folder and press Run; it does not need `npm install`.

## Connect an app that is already running

Enter its loopback HTTP/HTTPS URL under **Connect a local app**, or select
**Find running apps**. Then continue to Publish online. Only loopback origins
on ports 1024–65535 are accepted. Common database, SSH, mail, and desktop ports
are excluded from discovery.

The generic static website server blocks dotfiles, private file types,
directory listing, and paths outside the chosen folder. Framework development
servers retain their own file-serving rules; review what your app serves before
making it public.

## Downloads and requirements

- **Windows:** Microsoft Store MSIX, or the portable preview ZIP from the
  [GitHub Actions packages workflow](https://github.com/x1n-Q/LinkoraLocal/actions/workflows/desktop-build.yml).
- **Linux:** x64 `.deb` and portable `.tar.gz` from the same workflow. Flathub
  and Snap Store publication are future distribution steps.
- Supported initial Linux baseline: Ubuntu 22.04/24.04 x64 or compatible systems
  with the dependencies in the Debian package; broader distributions require testing.
- Windows 10 22H2 or Windows 11 x64; packaged .NET runtime is included.
- Runtime dependencies for *your project* are separate from the app's bundled runtime.

For a Debian-family system:

```sh
sudo apt install ./Linkora-Connect-Linux-x64-0.2.1.deb
linkora-connect
```

For the portable Linux build, extract it and run `./Linkora.Local` from the
extracted directory. The executable retains its legacy internal name to keep
Windows upgrades compatible. Install required system libraries if they are
missing; the portable archive does not install OS packages.

## Startup and stopping

**Activity & settings → Start at sign-in and reconnect my last hostname** is
optional. It reconnects only after the saved local origin is reachable. It does
not launch project commands after reboot.

- **Stop publishing** stops the connector and disables automatic reconnect.
- **Stop project** stops publishing and the project process tree Connect started.
- **Quit** stops Connect's project and connector processes.
- The Store package uses Windows StartupTask, disabled until you opt in. Windows
  Settings or organization policies can override startup permission.
- On Windows, closing the window with startup/reconnect enabled keeps the app
  in the tray. Use Quit to exit completely.
- On Linux, minimize the window to keep publishing. Closing it exits, so the app
  cannot become invisible on desktops without a tray host.
- A powered-off or sleeping computer cannot serve its local website.

## Credentials and upgrade compatibility

Browser authorization uses a matching short code; passwords never enter the app.
Device credentials are stored in Windows Credential Manager or the Linux
Freedesktop Secret Service (for example GNOME Keyring or a compatible KDE Wallet).
If saving to a Linux keyring is unavailable, sign-in can be used for that session
only. No plaintext credential file is created.

The Windows Store identity, `LinkoraLocal` application ID, `Linkora.Local.exe`,
Credential Manager target, and Windows preferences path are preserved. Only the
user-visible product name changes. A renamed package must match a reserved
Partner Center name before submission. See [the Store update guide](docs/MICROSOFT-STORE-UPDATE.md).

## Develop from Linux

Install .NET SDK 10 and run:

```sh
dotnet run --project src/Linkora.Local/Linkora.Local.csproj
```

Debug builds support `LINKORA_API_URL` for a local API. Release builds use
`https://api.linkora.top`. `LINKORA_LOCAL_DATA_DIR` is an optional data-directory
override intended for testing. Application settings contain no access token.

Build and test:

```sh
pwsh -NoProfile -File scripts/Test-Source.ps1
dotnet test tests/Linkora.Connect.Tests/Linkora.Connect.Tests.csproj -c Release -r linux-x64
```

On a machine with limited disk space, put generated build output in temporary storage:

```sh
dotnet test tests/Linkora.Connect.Tests/Linkora.Connect.Tests.csproj -c Release -r linux-x64 --artifacts-path /tmp/linkora-connect-build
```

Build Linux packages with `./scripts/Build-Linux.sh 0.2.1` (requires PowerShell 7
and dpkg-deb). Set `LINKORA_ARTIFACTS_DIR` and `LINKORA_BUILD_DIR` to choose output
and temporary build locations. The workflow builds Windows packages on a hosted
Windows runner; a Windows installation is not required on your development PC.

## Release checks

[QA checklist](docs/QA.md) covers clean install, the existing Store upgrade path,
project run/stop, browser consent, public HTTPS, tray behavior, and reconnection.
Automated tests cover portable project detection, URL validation, process-tree
cleanup, static-server file restrictions, and the desktop UI. They do not replace
an interactive Store upgrade check or a real signed-in tunnel test.

The Cloudflare connector is pinned in [`packaging/connectors.json`](packaging/connectors.json).
Downloads are verified against the pinned SHA-256; Windows builds additionally
verify Cloudflare's Authenticode signature.

## License

MIT. Avalonia and cloudflared are separate projects with their own licenses.
See [third-party notices](THIRD_PARTY_NOTICES.md), [privacy](PRIVACY.md), and
[security reporting](SECURITY.md).
