# Third-party notices

NootBook is released under the [MIT License](LICENSE). It uses the following third-party software and material.

## Bundled libraries

| Component | License |
| --- | --- |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (Avalonia, Desktop, Themes.Fluent, Fonts.Inter) | MIT; Inter font: SIL OFL 1.1 |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MIT |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) / SQLite | MIT / public domain |
| [System.Security.Cryptography.ProtectedData](https://github.com/dotnet/runtime) | MIT |
| [Velopack](https://github.com/velopack/velopack) (installer builds only) | MIT |
| [Phosphor Icons](https://github.com/phosphor-icons/core) | MIT, see `src/NootBook.Desktop/Assets/Licenses/Phosphor.txt` |
| .NET runtime (self-contained installer) | MIT |

## Optional tools downloaded on request

These are not included in the installer. NootBook downloads them only when you choose to install them, and each keeps its own license.

| Tool | Source | License |
| --- | --- | --- |
| mpv | github.com/mpv-player/mpv | GPL-2.0+ / LGPL-2.1+ |
| FFmpeg (gyan.dev essentials build) | github.com/GyanD/codexffmpeg | GPL-3.0 build |
| Piper and Python (python-build-standalone) | pypi.org, github.com/astral-sh/python-build-standalone | MIT / PSF; voice models have their own licenses |
| whisper.cpp and ggml models | github.com/ggml-org/whisper.cpp, huggingface.co/ggerganov/whisper.cpp | MIT |

## Sample material

- `samples/tears-of-steel/`: excerpt of **Tears of Steel** (Project Mango), (CC) Blender Foundation, https://mango.blender.org, licensed under [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). Subtitles from the Blender Foundation download site. Trimmed and re-encoded; not endorsed by the Blender Foundation. Full details in [ATTRIBUTION.md](samples/tears-of-steel/ATTRIBUTION.md). The cover is the official Tears of Steel poster from mango.blender.org, resized; the study cards in `cards.json` were generated once with NootBook's AI analysis (Gemini) and are part of this project.
