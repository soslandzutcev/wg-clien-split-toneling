# Windows release signing

Signing is optional until the project has a trusted certificate. A public repository alone does not grant access to the SignPath Foundation service.

## Enrollment

1. Read the [Foundation conditions](https://signpath.org/terms), enable MFA and [apply as the project owner](https://signpath.org/apply). Disclose the bundled, separately licensed sing-box 1.14.13 binary and the PDDL country dataset. Confirm that the Foundation accepts the distribution before enabling signing.
2. On approval, publish the Foundation credit required by its terms in the README signing policy. Confirm the named reviewers, signing approvers and privacy statement.
3. Connect only this repository to the [SignPath GitHub integration](https://docs.signpath.io/trusted-build-systems/github). Restrict the release policy to reviewed version tags, the Windows release workflow and GitHub-hosted runners. Protect the release tags and require a human approver. Use a submitter-only token.

## Artifact configuration

Generate the configuration in SignPath from the GitHub artifact ZIP containing only `WGSplit-x64.msi`. Use the [nested MSI signing example](https://docs.signpath.io/artifact-configuration/examples) and the actual paths from the upload.

- Require one copy each of `WGSplit.exe`, `WGSplitBroker.exe` and `WGSplit.Core.dll`. Apply timestamped Authenticode signatures to these three files and then the enclosing MSI with the same production certificate.
- Restrict PE product names to `WG Split` and enforce matching product and file versions for the three binaries. Check the MSI product and version against the release. Limit input paths to the expected files.
- Keep the original `sing-box.exe` byte for byte. Never sign third-party binaries with the project certificate.
- Return the ZIP with the same top-level MSI name. Test the configuration with a pre-release tag before publishing a stable version.

## GitHub Actions settings

Set the following repository variables under Settings → Secrets and variables → Actions.

| Variable | Value |
| --- | --- |
| SIGNPATH_ORGANIZATION_ID | Organization UUID |
| SIGNPATH_PROJECT_SLUG | Approved project slug |
| SIGNPATH_POLICY_SLUG | Release signing policy slug |
| SIGNPATH_CONFIGURATION_SLUG | ZIP and nested MSI configuration slug |
| SIGNPATH_PUBLISHER | Exact signing certificate subject as reported by PowerShell Get-AuthenticodeSignature |
| SIGNPATH_ENABLED | Set to `true` last, after adding the secret |

Store `SIGNPATH_API_TOKEN` as a GitHub Actions secret. Never put it in a repository file or issue. Keep the signing key with the provider.

## Release checks

When enabled, signing runs on version tag pushes and manual runs with publication selected. Approve the request in SignPath within 60 minutes after checking the source revision and build. The Windows job checks the returned installer signature, timestamp and publisher before installation. It verifies the installed application signatures and sing-box hash on a disposable runner. The release job publishes the tested MSI with a matching checksum. A failed signing request or validation stops release publication when signing is enabled.

Branches, pull requests and manual runs without publication build unsigned packages. A trusted signature identifies the publisher. SmartScreen may still warn for a new build.
