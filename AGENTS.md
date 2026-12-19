# Keep the prerelease API small.

Until 1.0, remove superseded APIs and failed approaches. Update examples, tests and first-party consumers with breaking changes and document them in release notes. Avoid aliases, shims and compatibility fallbacks.

Run `bash build.sh` and `bash negative.sh` before release. Bump the version only when ready to publish. A version increase on main triggers publication.
