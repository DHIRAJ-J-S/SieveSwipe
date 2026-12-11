# Contributing

## Bugs and ideas

Open an issue. For a bug, include your Windows version or Linux distribution, the steps to reproduce it, and the type of file involved. Report security problems privately instead: see [SECURITY.md](SECURITY.md).

## Code changes

1. Fork the repository and create a branch.
2. Make the change. For anything large, open an issue first.
3. Run the tests:

   ```powershell
   dotnet test tests/SieveSwipe.Tests
   ```

4. Open a pull request that says what changed and why.

GitHub Actions runs the tests and builds the installers for every pull request. You can download them from the run's page.

The file logic and parsers are in `src/SieveSwipe.Core`, the WinUI app is in `src/SieveSwipe`, and the Linux app is in `src/SieveSwipe.Linux`. Add a test when you change a parser or anything that deletes files.

Contributions are released under the [MIT license](LICENSE).
