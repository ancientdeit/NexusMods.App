# Build and release

The application targets `net9.0`. The repository pins .NET SDK `9.0.321` in [global.json](global.json). Apple Silicon macOS is for development and portable tests. Windows builds and packaging run on native GitHub-hosted Windows x64.

## Apple Silicon macOS

Install Git with submodule support, Git LFS and the arm64 SDK. The Microsoft download page offers a macOS arm64 installer. [.NET 9.0.321 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)

For a user-local SDK install, use the Microsoft install script and export both variables in the terminal running builds and tests. The test runner launches a native apphost that resolves the runtime through `DOTNET_ROOT`. [Microsoft dotnet-install script reference](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-install-script)

```sh
curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/nexus-dotnet-install.sh
bash /tmp/nexus-dotnet-install.sh --version 9.0.321 --architecture arm64 --install-dir "$HOME/.dotnet"
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export LANG=en_US.UTF-8 LC_ALL=en_US.UTF-8
dotnet --version
dotnet --info
```

From a clone of the fork, initialize the required source and documentation submodules and run the local tests. The SDK and synchronization tests exercise platform-independent behavior without allocating real 83 GB files.

```sh
git lfs install
git submodule update --init --recursive
dotnet restore NexusMods.App.sln
dotnet test tests/NexusMods.Sdk.Tests/NexusMods.Sdk.Tests.csproj -c Release
dotnet test tests/NexusMods.DataModel.Synchronizer.Tests/NexusMods.DataModel.Synchronizer.Tests.csproj -c Release
dotnet test tests/Games/NexusMods.Games.RedEngine.Tests/NexusMods.Games.RedEngine.Tests.csproj -c Release
```

The native Windows release pipeline supplies the Windows file extractor and packages the self-contained runtime. Use CI for ZIP and installer builds. This SDK line is retained for compatibility with the inherited source and has reached end of support. [Microsoft .NET 9 download and support notice](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)

## Windows validation and packaging

Enable Actions for the fork and use **Actions → Windows x64 build → Run workflow**, or dispatch it with GitHub CLI. Select the workflow run from the watch prompt. [GitHub workflow dispatch documentation](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)

```sh
gh workflow run build-windows.yml --ref main
gh run watch --exit-status
```

For a quick manual package, select **Skip the automated test suite** or run `gh workflow run build-windows.yml --ref main -f skip_tests=true`. This still builds the app, verifies package contents, generates checksums and starts the packaged app headlessly. Tagged releases always run the full configured suite.

The [Windows workflow](.github/workflows/build-windows.yml) also runs on pushes to `main` and `develop`, pull requests and version tags. Documentation-only pushes and pull requests skip the Windows build. A newer run on the same branch or pull request supersedes the older run. It checks out recursive submodules, restores public NuGet dependencies, builds Release, and runs the solution tests. The packaging job excludes tests marked as networking-dependent or flaky. Test reports are uploaded when available. Pull requests use read-only repository access.

The workflow builds PupNet from a pinned public revision and uses Inno Setup 6. The app builds with .NET 9. PupNet also needs a .NET 8 runtime. The Windows ZIP and setup use the [fork packaging configuration](src/NexusMods.App/app.custom-windows.pupnet.conf), which supplies a separate installer identity and packages the Windows x64 native libraries. The workflow verifies ZIP contents and records SHA-256 hashes, the version and the source commit.

To reproduce compilation and tests on a native Windows x64 development machine with the pinned SDK and Git LFS, run these commands from the repository root in PowerShell. Use the workflow's PupNet and Inno steps for distribution packaging.

```powershell
git submodule update --init --recursive
dotnet restore NexusMods.App.sln
dotnet build NexusMods.App.sln -c Release --no-restore -p:Version=0.21.1-custom.1
dotnet test NexusMods.App.sln -c Release --no-build --filter 'RequiresNetworking!=True&FlakeyTest!=True'
```

## Publish a version

Only a pushed tag in the form `v<major>.<minor>.<patch>-custom.<positive revision>` can publish a release. Branch and manual builds upload artifacts. After validating the desired commit on `main`, an authorized maintainer can create and push its version tag.

```sh
git switch main
git pull --ff-only origin main
git tag -a v0.21.1-custom.1 -m 'Nexus Mods App Custom 0.21.1-custom.1'
git push origin refs/tags/v0.21.1-custom.1
```

The tag job publishes an unsigned GitHub prerelease after Windows validation with the built-in `GITHUB_TOKEN`. Releases include the ZIP, setup executable, `SHA256SUMS.txt`, `BUILD-INFO.txt`, and notes identifying the source commit. The installer uses a numeric Windows version while **About** displays the full custom version. Inspect the Actions summary and step logs for failures. The workflow starts the packaged application in headless mode on Windows after verifying the ZIP. Interactive desktop startup and a live Cyberpunk installation require separate validation.
