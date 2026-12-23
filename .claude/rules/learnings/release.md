---
paths:
  - "scripts/release.sh"
  - "manifest.yml"
  - "src/Cordyceps/Cordyceps.csproj"
  - "releases/**"
  - "CHANGELOG.md"
---
# Learnings — release

- Never commit a `.gha`: `releases/` is gitignored build output and `release.sh publish` builds from the release commit. A tracked copy went stale on `develop` and was once shipped unbuilt. For testers, cut a pre-release.
- The version must match in `src/Cordyceps/Cordyceps.csproj` `<Version>`, root `manifest.yml` and `CHANGELOG.md`. `scripts/release.sh` sets all three; bumping one by hand is how `manifest.yml` sat at 1.4.0 while 1.4.9 shipped.
