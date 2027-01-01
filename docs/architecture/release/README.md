# Release procedure

The first release sets ModsBase, ZeroDay, the minimum ModsBase version required by ZeroDay and AllInOne to 0.1.0. Keep those four version properties independent. The release set lists ModsBase before ZeroDay. [Version properties](../../../build/version.props) · [Release set](../../../build/release-set.json)

## Package and verify

```sh
./scripts/package-mods.sh --mod ModsBase --shipping-refs /absolute/snapshot
./scripts/package-mods.sh --mod ZeroDay --shipping-refs /absolute/snapshot
./scripts/package-mods.sh --release-set --shipping-refs /absolute/snapshot
python3 -B scripts/package/test-package.py --shipping-refs /absolute/snapshot
```

The packager writes standalone archives to `dist/packages/<PackageId>/v<version>/` and the release set to `dist/release/v<bundleVersion>/`. Use `--out-dir` for a scratch run. The packager accepts identical retries and rejects conflicting files. It publishes the archives, two sidecars and `SHA256SUMS.txt` together. From the output directory, run `sha256sum -c SHA256SUMS.txt` to check the three ZIPs and two sidecars.

The package test uses two fresh source roots with different paths and source timestamps. It compares the four Release DLLs, embedded manifests, standalone archives, bundle, sidecars and checksum list. Synthetic tests also verify the archive layout and sequential extraction.

## Private dry run

Use the configured dry-run publisher for local packaging and internal verification. Keep the assets private. Record the commit, toolchain versions, reference lock and checksums with the verification results.

## Draft a public release

1. Confirm the public GitHub repository URL and mod-manager namespace, update the publisher fields in the release set, and set `dryRun` to `false`. Link the confirmed releases page from the player README. Configure protected `shipping-refs` and `release` environments and a tag ruleset for `v*` on the confirmed repository. Supply an HTTPS URL as `SHIPPING_REFS_URL` in `shipping-refs`. The private ZIP holds the locked `Managed/` and `BepInEx/core/` files at the archive root.
2. Run the full offline verification and the documentation gate with `--public-release`. Retain the results and verify the dependency and loader metadata against the package descriptors.
3. Push a protected `v<bundleVersion>` tag on the reviewed commit. The workflow checks publisher, tag and manifest consistency, tests reproducibility and creates a draft with all six files. It verifies the five hashes before upload. [Release workflow](../../../.github/workflows/release.yml)
4. Before public promotion, require operator sign-off for the exact commit, verification profile and package checksums on the agreed Windows and Proton or Steam Deck lab matrix. Check startup, gameplay and clean removal in the isolated lab. Claim named CustomItems support only after its locked binary contract and live co-installation pass. Reverify the draft asset hashes before publishing.
