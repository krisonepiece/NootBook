<p align="center">
  <img src="src/NootBook.Desktop/Assets/NootBook.svg" width="160" height="160" alt="NootBook logo">
</p>

<h1 align="center">NootBook</h1>

<p align="center">
  <strong>From Noot to Fluent.</strong><br>
  Learn a language from the shows and films you already love: watch, repeat, record yourself, and keep the lines worth remembering.
</p>

<p align="center">
  English · <a href="README.zh-Hant.md">繁體中文</a> · <a href="https://github.com/krisonepiece/NootBook/releases/latest">Download for Windows</a>
</p>

<p align="center">
  <img src="docs/images/en-video-study.webp" alt="Video study: the video on the left, bilingual subtitles on the right, the current line highlighted">
</p>

## Why NootBook?

Every child starts with **Noot! Noot!** and gets to full sentences by listening and copying, over and over. NootBook gives you the same loop with real dialogue: hear a line, say it back, compare, and keep going until it sounds natural.

- **Learn from real dialogue.** Load a video with its subtitles and study line by line, with the original and your translation side by side.
- **Shadow until it sticks.** Loop one line or a few, slow it down, record yourself and play it back against the original.
- **Keep what matters.** Turn a whole line or a few selected words into a study card with its meaning, usage and source.
- **Practice a little, review on time.** Short practice rounds, plus review cards that come back when they are due.
- **Stay in control.** Everything lives on your computer. AI is optional and only runs when you ask for it.

## Try it in a minute

Install NootBook and open it. The shelf already holds **Tears of Steel**, a two-minute sci-fi clip with English and Traditional Chinese subtitles and study cards already made by NootBook's AI analysis.

1. Choose **Continue watching** to open video study. The first time, NootBook offers to install the mpv player for you.
2. Pick any line to jump to it, loop it, record yourself and compare.
3. Open the notebook to browse the study cards, then choose **Practice** for a quick round.

| Library | Study cards | Practice |
| --- | --- | --- |
| <img src="docs/images/en-library.webp" alt="Library with the Tears of Steel notebook"> | <img src="docs/images/en-study-cards.webp" alt="Study cards with meaning, source line and usage"> | <img src="docs/images/en-practice.webp" alt="A practice question"> |

## Study your own videos

1. Choose **Create notebook** and add the original subtitles (SRT or WebVTT), an optional translation, and the video. Subtitles embedded in the video work too.
2. No subtitles? Choose **Generate subtitles** to transcribe the video on your computer with whisper.cpp.
3. Under **Edit subtitles**, fix lines, align the translation, and clean up bracketed notes, speaker names, music symbols and formatting tags in one step.
4. Add the episodes of a series or the units of a course and they stay together on the shelf.

## Optional AI

Connect Gemini, OpenAI, Claude, Ollama or any OpenAI-compatible endpoint with the AI settings icon, using your own API key. AI can suggest study cards from a whole notebook, fill in a translation, complete a card, or explain words and lines while you watch: meaning, base form, usage, pattern and a new example, saved as a study card in one click. You see the estimated size before anything is sent, and only subtitle text leaves your computer: never your videos, recordings or study history.

## Install

NootBook runs on **Windows 10 and 11 (x64)**.

1. Download the file ending in **`-Setup.exe`** from the [latest release](https://github.com/krisonepiece/NootBook/releases/latest).
2. Run it. Windows may show a SmartScreen notice because the installer is not code-signed yet; choose **More info → Run anyway**.

Helper tools are downloaded only when you first need them, with a progress bar in the app:

| Tool | Used for |
| --- | --- |
| mpv | Playing video in video study |
| FFmpeg | Cutting original-audio clips for cards |
| whisper.cpp | Generating subtitles on your computer |
| Piper | Reading cards aloud offline |

NootBook checks for a new version when it starts and shows a notice at the top of the window when one is available. You can also check manually, or turn off the automatic check, under **Settings → Updates and about**.

## Sharing and backup

| File | Use |
| --- | --- |
| `.pinpack` | Share a notebook: subtitles, study cards and cover, optionally with original-audio clips. No video or local paths; the recipient links their own copy of the video. |
| `.nootbackup` | Move your favorites, notes, review history and practice progress to another computer |

## Contributing

Bug reports and pull requests are welcome. When [opening an issue](https://github.com/krisonepiece/NootBook/issues), include the app version, your Windows version and the steps to reproduce. Please leave out API keys, personal data and copyrighted subtitles.

To build from source, see the [development guide](docs/development.md). The [development plan](docs/plan.md) describes where the project is heading.

## License

NootBook is released under the [MIT License](LICENSE). Third-party libraries, the optional tools and the sample material are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The sample clip is from *Tears of Steel*, (CC) Blender Foundation, [mango.blender.org](https://mango.blender.org), licensed under [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). See [samples/tears-of-steel](samples/tears-of-steel/ATTRIBUTION.md).
