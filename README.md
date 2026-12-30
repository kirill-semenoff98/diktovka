<div align="center">

# Diktovka · Диктовка

**Offline voice typing for Windows**

[Download for Windows x64](https://github.com/kirill-semenoff98/diktovka/releases/latest) · [Читать по-русски](#диктовка-для-windows) · [Build from source](#build-from-source) · [MIT](LICENSE)

<img src="docs/demo-en-US.png" alt="The widget while idle, recording, transcribing and inserting, beside a history of example dictations" width="576">

</div>

Click in a text field, tap the microphone and speak. Click the red square to stop. Diktovka transcribes locally and tries to insert the result in the original field. You decide when to send it. No account, API key or cloud recognition service is needed.

### History and controls

| Pin or delete | Recording and pinned entries | Tray menu and paste results |
| :---: | :---: | :---: |
| [![History menu](docs/history-en.png)](docs/history-en.png) | [![Light theme and recording timer](docs/pins-en.png)](docs/pins-en.png) | [![Tray menu and widget messages](docs/controls-en.png)](docs/controls-en.png) |

## Get started

1. Open [Releases](https://github.com/kirill-semenoff98/diktovka/releases/latest) and download the **portable** ZIP. It contains the app, CPU engine and Whisper large-v3-turbo Q8_0. The automatically generated source archives contain code only.
2. Extract the whole ZIP to a writable folder on Windows 10 or 11 x64 with .NET Framework 4.8. Start **Диктовка.exe**. Allow desktop apps to use your microphone. If a runtime DLL is missing, install the [Microsoft Visual C++ x64 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe).
3. Drag the widget into place. Click the arrow to open history, or right-click the widget for settings. You can dictate for up to ten minutes per recording.

**Updating an existing installation** with the same model and whisper.cpp b5907? Exit via the tray icon and extract the **update** ZIP over the app folder. Keep your engine and model directories. Settings and history live in your Windows profile.

**Optional NVIDIA acceleration.** Close the app. In PowerShell, from the extracted folder, run `.\install-engine.ps1 -Destination . -Cuda`. This needs internet access and a compatible NVIDIA driver. The script verifies the downloads and installs the CUDA engine alongside the CPU fallback. Review [third-party terms](THIRD_PARTY.md) first.

## What to expect

| Feature | Behavior |
| --- | --- |
| Spoken language | Whisper detects it per recording across the languages supported by the model. The intended output is a transcript in the original language. Start a new recording when switching languages. Short or mixed speech can produce errors or unintended translation. |
| Interface | Russian on Russian-language Windows, English everywhere else. Keyboard layout has no effect. |
| Text entry | Keep the original field open. Chromium editors may require a temporary clipboard paste. If the widget says **Check text**, verify the field before pasting again. |
| History | Click an entry to copy its full text. The 20 latest ordinary entries expire on Windows restart. Pinned entries remain until unpinned or deleted. |
| Start with Windows | Off by default. Right-click the widget or tray icon to toggle a shortcut in your Windows Startup folder. Turn it off before moving or removing the app. |
| Window context | Off by default. When enabled, the widget extracts words from the active window through Windows accessibility APIs to help with names and terminology. Filters cannot catch every sensitive word. |

Audio is processed locally in memory. Transcripts are stored under `%LOCALAPPDATA%\KirDictation` with Windows DPAPI for the current user. Clipboard history, sync services and destination apps may keep copies. [Privacy notes](SECURITY.md) · [User guide](docs/Guide.en.txt) · [Test coverage](docs/Testing.md)

## Диктовка для Windows

Поставьте курсор в нужное поле, нажмите на микрофон и говорите. Нажмите красный квадрат для остановки. Виджет распознаёт речь на компьютере и пытается вставить текст в исходное поле. Отправку сообщения вы контролируете сами.

[Скачать для Windows x64](https://github.com/kirill-semenoff98/diktovka/releases/latest) · [Инструкция](docs/Guide.txt) · [Русский интерфейс](docs/demo-ru-RU.png)

| Меню записи | Закрепление и таймер | Меню и состояния виджета |
| :---: | :---: | :---: |
| [![Действия с записью](docs/history-ru.png)](docs/history-ru.png) | [![Светлая тема и таймер записи](docs/pins-ru.png)](docs/pins-ru.png) | [![Меню в трее и результаты вставки](docs/controls-ru.png)](docs/controls-ru.png) |

- **Первая установка.** Распакуйте архив **portable** целиком и запустите **Диктовка.exe**. Модель и движок для процессора уже внутри. Для работы без сети больше ничего скачивать не нужно, если системные компоненты установлены.
- **Обновление.** Если уже есть тот же движок b5907 и модель, закройте виджет через значок у часов и распакуйте архив **update** поверх программы. Папки с движком, моделью и личными данными сохраняются.
- **Ускорение NVIDIA.** Закройте виджет и выполните в PowerShell из папки приложения `.\install-engine.ps1 -Destination . -Cuda`. Для установки нужны интернет и совместимый драйвер. [Условия сторонних компонентов](THIRD_PARTY.md).
- **Языки.** На русской Windows интерфейс русский, на остальных системах английский. Язык речи определяется отдельно для каждой записи. При смене языка лучше начать новую запись. В коротких и смешанных фразах возможны ошибки и непреднамеренный перевод.
- **История.** Стрелка открывает список. Щелчок копирует запись целиком. После перезагрузки Windows остаются закреплённые записи. Если видите «Проверьте», сначала проверьте поле, чтобы не вставить текст дважды.
- **Автозапуск.** В меню по правой кнопке мыши нажмите «Автозапуск · выкл.», чтобы запускать виджет при входе в Windows. Повторное нажатие удаляет ярлык. Перед переносом или удалением программы выключите автозапуск.
- **Приватность.** Распознавание локальное. Контекст активного окна выключен по умолчанию. Буфер Windows и другие программы могут сохранять текст. [Подробнее](SECURITY.md).

## Build from source

Use 64-bit PowerShell on Windows with .NET Framework 4.8, the built-in C# compiler, and curl.exe. Run from the repository root.

```powershell
.\build.ps1 -Tests
.\install-engine.ps1
.\dist\Диктовка.exe
```

The build itself works offline. The installer downloads pinned dependencies into `.cache` and verifies SHA-256 before use. Add `-Cuda` for NVIDIA support. Pass `-Cache <folder>` to reuse verified archives and model files. Run `.\package.ps1` to produce the portable ZIP, the app update and SHA-256 sums in a fresh `dist\packages` directory.

[Source](source) · [Tests](qa) · [Contributing](CONTRIBUTING.md) · [Changes](CHANGELOG.md) · [Third-party notices](THIRD_PARTY.md)

The previews use the app's own renderer and fictional example text.
