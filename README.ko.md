[English](README.md) | 한국어

# Simple Translate

Simple Translate는 일상의 글을 온라인 서비스에 보내지 않고 내 PC에서 번역하려고 만들었습니다. 복사한 문장, 대화 메시지, 파일이나 폴더 이름 같은 것들입니다. 작은 프로그램 하나가 로컬 번역 모델을 내려받아 실행하고, 결과를 팝업으로 보여 줍니다.

## 실행 환경

- Windows 10 또는 11 (64비트), .NET Framework 4.8
- 여유 공간 약 1.5GB (상세 풀이 모델 포함 시 약 5GB)
- CPU만으로 동작합니다. Vulkan을 지원하는 GPU는 선택 사항입니다.

## 설치와 사용

1. `Simple-Translate.exe`를 전용 폴더에 둡니다. 내려받는 파일은 그 옆의 `bin`, `models`에 저장됩니다.
2. 실행한 뒤 **모델 내려받기**를 누르고, CPU 또는 GPU를 골라 **모델 로드**를 누릅니다.
3. 문장을 복사하고 **Ctrl+Alt+T**를 누릅니다. 항상 위에 있는 팝업에 복사한 문장, 뜻, 그리고 상세 풀이 모델이 있으면 단어별 풀이가 나옵니다. 한국어는 중국어 간체로, 그 밖의 언어는 한국어로 번역합니다.
4. **언로드**를 누르거나 창을 닫으면 메모리가 해제됩니다. 최소화하면 트레이에 남습니다.

상세 풀이 모델은 선택 사항입니다. **상세 풀이 모델도 받기**를 체크해 내려받은 뒤 다시 로드합니다. 풀이는 모델이 생성한 것이라 틀릴 수 있습니다.

코드 서명이 없어 Windows가 경고를 띄울 수 있습니다.

### 선택: 웹 텔레그램용 Chrome 확장

저장소의 `extension` 폴더는 웹 텔레그램 화면에 보이는 메시지를 사이드 패널에 번역하는 부가 기능입니다. `chrome://extensions`에서 개발자 모드를 켜고 **압축해제된 확장 프로그램을 로드**로 이 폴더를 고릅니다. Simple Translate에서 모델을 로드해 두어야 합니다. 실험적인 기능입니다.

## 빌드

`build.cmd`를 실행합니다. Windows에 포함된 C# 컴파일러를 사용합니다.

## 라이선스

Simple Translate의 라이선스는 아직 정하지 않았습니다. 내려받는 구성 요소는 각자의 라이선스를 따릅니다: [llama.cpp](https://github.com/ggml-org/llama.cpp) (MIT), [Hy-MT3 1.8B](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) (Apache 2.0), [Gemma 4 E2B](https://huggingface.co/google/gemma-4-E2B-it-qat-q4_0-gguf) (Apache 2.0).
