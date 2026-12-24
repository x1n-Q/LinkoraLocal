# Privacy

Linkora Connect (formerly Linkora Local) has no analytics, advertising,
automatic crash uploads, or behavioral telemetry.

## Data that stays on this computer

- Selected project path, detected project type, and supported run commands.
  Connect reads package.json or web project metadata to build the command picker.
- Listening local ports, and process names/identifiers where the OS makes them available.
- HTTP titles discovered by probes of local web services.
- The device access token, in Windows Credential Manager or the Linux desktop
  Secret Service. A missing Linux keyring allows session-only sign-in.
- Project output, retained in a bounded, in-memory activity view.
- Non-secret preferences and bounded application diagnostic files in the user's
  application data directory. Logs may include project paths and error details.

Choosing a folder does not run its code. Pressing Run starts the selected
command as the current OS user. Connect does not upload project source to Linkora,
install dependencies, read editor history, or read terminal history.

## Data sent to Linkora

Browser/device sign-in sends the computer label and normal request metadata
(including source IP and user agent). Hostname setup and reconnect send the
selected hostname and loopback origin. Optional startup/reconnect repeats the
approved device's API requests when restoring the saved connection. Linkora
records security-relevant device and tunnel actions in its audit log.

## Public website traffic

After Publish, Cloudflare carries traffic from the public hostname to your
selected local server. That server controls which files and responses it makes
public. The built-in static website helper blocks hidden/private file types and
directory listings; framework servers and project code have their own rules.
Cloudflare's terms and privacy policy apply to traffic through Cloudflare Tunnel.

Access tokens and tunnel credentials are not written to settings or diagnostic
logs. The connector receives its credential in its process environment, not its
command line. Project output can contain secrets printed by the project's own
code: inspect it before sharing a screenshot or copying it into a bug report.
