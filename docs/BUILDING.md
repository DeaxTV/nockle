# Building and changing Nockle

You need Windows and the [.NET 11 SDK](https://dotnet.microsoft.com/download). In the project's folder, build it:

    powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1

Then start it:

    .\App\Nockle.exe

To quit, right-click the notch.

## Where things are

| Folder | What is in it |
|---|---|
| `src\Notch` | the notch, with music, shelf, copies, notes and weather |
| `src\Ai` | the AI apps and their characters |
| `src\Dock` | the dock, Alt+Tab, and hiding the taskbar |
| `src\Start` | Start, search and the uninstaller |
| `src\Core` | what all of them share: settings, glass, animations |
| `setup` | the installer; its page with the parts is `src\Core\Parts.cs`, which Nockle's first start uses too |
| `docs` | the page, the guide and the pictures |

`build.ps1` builds Nockle, `setup.ps1` makes the setup file.

If you share a changed version, put your own address into `src\Core\Updates.cs`, or it will tell people about ours.

## A new version

GitHub builds every change.

1. Raise `<Version>` in `src\Nockle.csproj` and push it to `main`.
2. A few minutes later there is a draft with the finished setup under Releases. Write what's new.
3. Press Publish. Every Nockle hears about it within a day.
