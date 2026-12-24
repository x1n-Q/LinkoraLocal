# Third-party notices

## Avalonia

Avalonia is used under the MIT license. Source and license:
https://github.com/AvaloniaUI/Avalonia

Avalonia packages also include their graphics/text backend dependencies and
associated notices. These remain in the published application output.

## .NET

Self-contained releases include the Microsoft .NET runtime. The runtime's
license and third-party notices are included in the published output.
https://github.com/dotnet/runtime

## cloudflared

Release packages bundle a pinned official Cloudflare cloudflared connector,
licensed separately under Apache-2.0. Source, license, and required notices:
https://github.com/cloudflare/cloudflared
https://github.com/cloudflare/cloudflared/blob/master/LICENSE

The binary is downloaded during packaging, checked against a pinned SHA-256,
and verified for its Cloudflare Authenticode signature on Windows. Source
checkouts do not contain a connector binary.

## Project runtimes

Node.js/npm, Python, PHP, and a project's .NET SDK are installed separately by
the user. They are not bundled as project runtimes in Linkora Connect. The
included hello-linkora example uses Node.js built-in modules and no npm packages.
