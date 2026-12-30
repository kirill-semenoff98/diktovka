# Third-party components

Diktovka's C# code and build scripts are covered by [MIT](LICENSE).
The following components have their own copyright notices and terms.

| Component | Source | License |
| --- | --- | --- |
| whisper.cpp and ggml binaries | [ggml-org build b5907](https://github.com/ggml-org/whisper.cpp/releases/tag/b5907) | [MIT, ggml authors](docs/whisper.cpp-LICENSE.txt) |
| Whisper large-v3-turbo weights, Q8_0 | [ggerganov conversion](https://huggingface.co/ggerganov/whisper.cpp/blob/main/ggml-large-v3-turbo-q8_0.bin) of [OpenAI Whisper](https://github.com/openai/whisper) | [MIT, OpenAI](docs/Whisper-LICENSE.txt) |
| Optional CUDA 12.4 runtime and cuBLAS | Optional Windows CUDA archive from the same ggml-org release | [NVIDIA terms](https://docs.nvidia.com/cuda/archive/12.4.0/eula/index.html) |

The Windows CPU package includes the CPU runtime and model. The optional CUDA download contains NVIDIA libraries. They are separate from the MIT-licensed application. Review NVIDIA's terms before installing or redistributing those libraries.

The installer script pins each download by SHA-256. Model digest
'317eb69c11673c9de1e1f0d459b253999804ec71ac4c23c17ecf5fbe24e259a1'.

[VoiceType](https://github.com/RodVerruck/VoiceType) was a reference during development. Its application and configuration are not required.
