# Security and privacy

Support targets the latest stable release. Do not publish a working exploit, microphone recordings, history files or clipboard data in a public issue. Use the private vulnerability reporting option on the repository Security tab when available. Otherwise open an issue asking for a private reporting channel without disclosing sensitive details.

Recognition runs locally. Audio is passed through memory and pipes to a local process. Dictation history uses Windows DPAPI for the current Windows user. This does not isolate it from software running as that user. Windows clipboard history, sync tools and the destination application may retain text. Pasting can temporarily replace clipboard contents. Avoid dictation into confidential fields.

Window context is optional and off by default. Windows accessibility data may include sensitive words. Filtering is best effort. Turn context off before handling private data. Do not mix the executable with untrusted model or DLL files.

## Безопасность

Сообщай об уязвимостях через закрытую форму на вкладке Security, если она доступна. Иначе попроси приватный канал в Issues без описания уязвимости. Не публикуй аудио, историю и содержимое буфера. Поддерживается последняя стабильная версия.

Windows DPAPI защищает историю для текущей учётной записи. Программы, работающие с её правами, могут получить доступ к данным. История буфера Windows, синхронизация и приложение-получатель могут сохранять текст. Отключай контекст окна при работе с личной информацией.
