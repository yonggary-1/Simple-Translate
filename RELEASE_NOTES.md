## Simple Translate 0.2

Replaces 0.1, which had serious faults. Please update.

**New**
- Text is translated in the always-on-top popup as soon as you copy it (replaces the Ctrl+Alt+T hotkey)
- Choice of translation model: Hy-MT3 1.8B (recommended for Traditional Chinese) or Gemma 4 E2B
- Automatic direction: Korean to Simplified Chinese, other languages to Korean
- Word-by-word explanation shows readings and the meaning of each character (can contain mistakes)
- Dictionary icon and MIT license

**Fixed**
- The load button was enabled again while a model was already loaded
- Unloading during a load could leave the window stuck
- A stopped model server is now noticed
- On PCs with two GPUs the model was split across both

**Known limit**
- The Chrome extension has been tested with sample pages, not yet with the real Telegram Web
