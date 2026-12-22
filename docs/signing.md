# Code signing

The release workflow signs `Lethe.exe` when two repository secrets exist. Without them it still publishes a release,
with SHA-256 checksums and a GitHub build provenance attestation.

## What signing does

- Windows shows **Konko Maji** as the publisher instead of "Unknown publisher".
- Windows SmartScreen warnings stop once the certificate has built reputation. Azure Trusted Signing certificates build it quickly.
- A self-signed certificate does **not** help. Windows does not trust it.

## Get a certificate

Pick one:

| Option | Cost | Notes |
|---|---|---|
| [SignPath Foundation](https://signpath.org) | Free for open source | Apply with the repository. SignPath signs through its own GitHub Action. |
| [Azure Trusted Signing](https://learn.microsoft.com/azure/trusted-signing/) | About USD 10 per month | Identity check by Microsoft. Uses its own GitHub Action. |
| OV code-signing certificate (.pfx) | About USD 200 to 400 per year | Works with the existing workflow step below. |

## Use a .pfx certificate

1. Export the certificate with its private key as `cert.pfx`, protected by a password.
2. Encode it:
   ```powershell
   [Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx")) | Set-Clipboard
   ```
3. In GitHub, open **Settings > Secrets and variables > Actions** and add:
   - `SIGNING_CERT_PFX_BASE64`: the clipboard contents
   - `SIGNING_CERT_PASSWORD`: the password
4. Push a new tag, for example `git tag v1.0.1 && git push origin v1.0.1`.

The workflow signs with SHA-256, adds a DigiCert timestamp, verifies the signature, and fails the release if it
does not verify. It deletes the certificate file from the runner after signing.

## Verify a release

```powershell
Get-FileHash Lethe.zip -Algorithm SHA256              # compare with SHA256SUMS.txt
gh attestation verify Lethe.zip --repo konkomaji/lethe  # proves GitHub Actions built it from this repo
Get-AuthenticodeSignature .\Lethe.exe                   # shows the signer, once releases are signed
```
