# Code signing

**The Windows installers and executables of the DockStudio apps are not digitally signed yet.**
Windows may therefore show a SmartScreen warning ("unknown publisher") the first time an installer is started.
Code signing is planned for a later stage of the project; this page will be updated when it is in place.

## Where the installers come from

- The installers are built by the release workflows in `.github/workflows/` (GitHub Actions) from a tagged commit of
  this repository, and published on [getdockstudio.it](https://getdockstudio.it) and
  [screenlove.it](https://screenlove.it). Download them only from there or from the project's GitHub releases.
- The bundled open source components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Privacy policy

These programs do not transfer any information to other networked systems unless specifically requested by the
user or the person installing or operating them, with these exceptions, all described in the app and on the website:

- **Update check**: at most once a day the app reads the latest version number from the project website
  (getdockstudio.it or screenlove.it, with GitHub as fallback). It can be turned off in the settings.
- **Anonymous usage statistics** and **error reports**: sent only if the user opts in, at installation or on first
  start. Both boxes start unchecked. Statistics contain a random identifier, the app version, the Windows version
  and usage time; error reports contain the error type and the code location, without file names or personal data.

Captures, documents and other user files never leave the computer.

## Contact

Issues: https://github.com/RETC3/DockStudio/issues
