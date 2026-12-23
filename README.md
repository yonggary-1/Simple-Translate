English | [한국어](README.ko.md)

# Simple Translate

Simple Translate exists to translate everyday text on your own PC, without sending it to an online service: a sentence you copied, a chat message, a file or folder name. It is one small program that downloads a local translation model, runs it, and shows the result in a popup.

## Requirements

- Windows 10 or 11, 64-bit, with .NET Framework 4.8
- About 1.5 GB of free disk space (about 5 GB with the explanation model)
- CPU is enough. A GPU with Vulkan support is optional.

## Install and use

1. Put `Simple-Translate.exe` in a folder of its own. Downloads go into `bin` and `models` next to it.
2. Run it and pick the translation model: **Hy-MT3 1.8B** (small, recommended for Traditional Chinese) or **Gemma 4 E2B** (3.35 GB, translates and explains with one model). Then press **모델 내려받기** (download), choose CPU or GPU, then press **모델 로드** (load). The interface is in Korean.
3. A small popup opens and stays on top. Copy text in any program and it is translated automatically: the copied text, its meaning and, with the explanation model, a word-by-word explanation. Korean is translated into Simplified Chinese; other languages into Korean. Close the popup or untick **복사하면 팝업으로 자동 번역** to stop it.
4. The main window also translates text you type. Changing the model or CPU/GPU while loaded switches at once. Press **언로드** (unload) or close the window to free memory.

The explanation model is optional: tick **상세 풀이 모델도 받기** before downloading, then load again. Its explanations are machine generated and can be wrong.

Windows may warn about the program because it is not code signed.

### Optional: Chrome extension for Telegram Web

The repository folder `extension` adds a side panel that translates the messages visible in Telegram Web. Open `chrome://extensions`, turn on developer mode, choose **Load unpacked** and select that folder. Keep a model loaded in Simple Translate. This feature is experimental.

## Build

Run `build.cmd`. It uses the C# compiler included with Windows.

## License

Simple Translate is released under the MIT License (see `LICENSE`). The downloaded components have their own licenses: [llama.cpp](https://github.com/ggml-org/llama.cpp) (MIT), [Hy-MT3 1.8B](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) (Apache 2.0), [Gemma 4 E2B](https://huggingface.co/google/gemma-4-E2B-it-qat-q4_0-gguf) (Apache 2.0).
