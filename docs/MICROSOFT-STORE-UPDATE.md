# Update Linkora Local to Linkora Connect

Use the existing Partner Center product, Store ID **9N5RQR772P5P**.

1. Product management → Manage app names → reserve **Linkora Connect**.
2. Product management → Product identity → copy **Package/Identity/Name**,
   **Package/Identity/Publisher**, and **Publisher display name** exactly.
   These are public identity values, not a password or signing key.
3. Open GitHub Actions → **Store Package** → Run workflow. Choose the branch
   containing the Connect update and supply those values. Choose a package
   version higher than the currently published package, for example `0.2.0.0`
   if that is higher. Windows MSIX is a separate package from the Linux release.
4. Download `Linkora-Connect-Store-<version>` from the completed run. The artifact
   contains `LinkoraConnect_<version>_x64.msix` and its SHA-256 checksum.
5. Test an update over the existing Store installation on a Windows test machine
   or VM, including saved account and hostname state. Direct sideload testing
   needs an appropriately trusted test signature; it is not the same as Store
   distribution. The Store signs the accepted package.
6. In the existing product, create a new submission and upload the MSIX.
   Select **Linkora Connect** under the Store listing's Product name in each
   applicable language. Update screenshots, description, requirements, and
   certification notes, then review and submit through Partner Center.

Keep these internal values stable:

- The existing Package/Identity/Name and Publisher.
- Application ID `LinkoraLocal`.
- Executable `Linkora.Local.exe`.
- Existing Windows preference path and Credential Manager target.

The package's DisplayName and VisualElements names are **Linkora Connect**.
Reserving a name does not change the package identity. Microsoft can reject a
package display name that is not reserved for this product; reserve it first.
The build workflow does not submit or publish your Store listing automatically.

PowerShell alternative, on a Windows build runner:

```powershell
./scripts/Get-Connector.ps1 -Runtime win-x64 -OutputPath artifacts/tools/cloudflared.exe
./scripts/Build-MSIX.ps1 `
  -IdentityName 'EXACT_EXISTING_IDENTITY_NAME' `
  -Publisher 'CN=EXACT_EXISTING_PUBLISHER' `
  -PublisherDisplayName 'EXACT_EXISTING_DISPLAY_NAME' `
  -Version '0.2.0.0' `
  -CloudflaredPath artifacts/tools/cloudflared.exe
```

References:

- https://learn.microsoft.com/en-us/windows/apps/publish/partner-center/msix/manage-app-name-reservations
- https://learn.microsoft.com/en-us/windows/apps/publish/store-readiness-checklist
