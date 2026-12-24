# Linkora Connect 0.2.1 release QA

## Automated checks

Run the source scan/build and cross-platform test project. GitHub runs these on
Windows and Ubuntu. The process integration tests run only isolated temporary
fixtures; they do not touch an existing member hostname or hosting project.

## Linux desktop

- Install the `.deb` on Ubuntu 22.04 and 24.04 x64, or extract the portable archive.
- Start from the application menu and terminal; verify icon, branding, text,
  folder picker, and clipboard on X11 and Wayland desktop sessions.
- Choose `samples/hello-linkora`; Run; open the local URL; view project output;
  Stop; confirm the process and any children have stopped.
- Repeat with a static folder and a real project for each advertised runtime.
- Missing runtime/dependencies, occupied port, and invalid project show useful errors.
- Sign in through the browser, compare the code, approve, then reconnect a test
  managed-tunnel hostname. Check public HTTPS in a separate browser.
- Cancel and expire browser authorization. Sign out, relaunch, and confirm token
  revocation. Test locked/missing keyring: sign-in is session-only, never plaintext.
- Enable startup/reconnect; sign out/in to the desktop; the window stays
  discoverable and reconnects when the saved origin is available. No project
  command executes automatically. Disable and check the autostart entry is removed.
- Close/quit and verify project/connector processes stop. Minimize and confirm
  publishing continues. Tray controls work where the desktop provides a tray host.

## Windows Store upgrade

- Install the currently published Linkora Local from Store; connect a test account.
- Record its preferences and an existing managed-tunnel hostname.
- Install the new package through a supported Store test/flight path or a matching,
  trusted test-signing setup. The Store identity/application ID must match.
- Confirm this updates the existing product, rather than creating a second app.
- Confirm stored account, hostname, and startup preference survive the update.
- Run the sample and real projects, including a project directory containing spaces.
- Enable startup/reconnect; close to tray; open/stop/quit from the tray; test reboot
  with the saved service absent and later available.
- Run Windows App Certification Kit and inspect the Store submission requirements.

## Distribution

- Compare artifacts to their SHA-256 files.
- MSIX display name is reserved for the existing Partner Center product.
- Package version is greater than the currently published version.
- The visible name is Linkora Connect; internal Store identity is unchanged.
- README, privacy, screenshots, and Store text describe the shipped behavior.
- Flathub and Snap publication are not part of this initial release.
