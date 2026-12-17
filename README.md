# Calepin

A text editor for text. Calepin has the text features of Notepad++ in a modern window, light or dark: colors and folding
for about 50 languages, JSON tools, and none of the rest of the programming tools: no macros, no Run menu, no plugins.

**[Website](https://sunlayggx.github.io/calepin/)** · **[Download the installer](https://github.com/SunlayGGX/calepin/releases/latest)** (Windows 10 or 11, 64-bit)

![Calepin](docs/img/site-light.png)

## What is in it

- **Editing**: column mode, several carets, column editor, line operations, sorting, case, blanks, line endings, paste special,
  auto-completion of words and paths, automatic pairs, change history, undo across saves.
- **Languages**: colors and folding for about 50 languages and file types (JSON, XML, HTML, Markdown, C#, Python, PowerShell...),
  chosen from the file name or from the Language menu. JSON: format, compact, and a check that lists every problem.
- **Search**: find, replace, mark, regular expressions, find and replace in files, bookmarks, five token styles, characters in a range.
- **Files**: tabs, two views, sessions, unsaved text kept between runs, over 50 encodings, reload on change, log monitoring, saving as
  administrator, printing.
- **Window**: command search (F1), document map, folder panel, clipboard history, character panel, full screen, post-it and
  distraction-free modes, editable shortcuts.
- **Updates**: a check every 15 days (or from the Help menu), then download, SHA-256 verification and install on your click.

Default shortcuts are those of Notepad++.

### Differences from Notepad++

- Regular expressions use the .NET engine instead of Boost. `\R`, `\h`, `\K`, `\1`, `$1`, `\U \L \E \u \l` work the same;
  possessive quantifiers (`a++`) and conditional replacements (`(?1...)`) do not.
- Files of 2 GB and more are not opened.
- Colors come from one palette for all languages, light and dark. There is no style editor and no user-defined language.
- The interface is in English only. The installer also speaks French.
- "Edit with Calepin" is under "Show more options" in the Windows 11 right-click menu.

## Privacy

The update check is the only network request: it reads the latest release from the GitHub API and sends no data about you.
Unsaved text and settings stay in `%AppData%\Calepin`.

## Command line

```
Calepin.exe [options] [file ...]
  -n<line> -c<column> -p<position>     where to put the caret
  -ro  -monitor                        read-only, follow the file as it grows
  -multiInst  -nosession               separate window, no previous session
  -openSession <file>                  open a saved session
  -openFoldersAsWorkspace <folder>     show a folder in the side panel
  -alwaysOnTop
```

## Build

Needs the .NET 10 SDK, Visual Studio with the C++ x64 tools (to compile Scintilla) and [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
.\build.ps1          # build\installer\Calepin-<version>-setup.exe
.\build.ps1 -Test    # runs the self-test first
```

`native\build-scintilla.ps1` downloads the official Scintilla source, checks its hash and compiles it. It also regenerates
`src\Calepin\Sci.g.cs`, the list of its constants.

| Where | What |
|---|---|
| `src/Calepin/TextOps.cs`, `Search.cs`, `TextFormat.cs` | text logic without any interface |
| `src/Calepin/Editor.cs` | the Scintilla window and its WPF host |
| `src/Calepin/Languages.cs`, `JsonTool.cs` | languages for Lexilla, JSON format and check |
| `src/Calepin/MainWindow.*.cs` | files, editing, search, views, command table |
| `tests/Program.cs` | self-test: the logic, then the real commands on a hidden window |
| `installer/`, `docs/` | Inno Setup script, website |

## License

[MIT](LICENSE). Built on [Scintilla and Lexilla](https://www.scintilla.org/) by Neil Hodgson, under their own
[license](https://www.scintilla.org/License.txt). Calepin is an independent project, not affiliated with Notepad++.
