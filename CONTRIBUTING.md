# Contributing to Diktovka

Bug reports and pull requests in English or Russian are welcome.

1. Reproduce the issue with a synthetic sentence and an empty test folder.
2. Describe the Windows version, display language, app version, CPU or CUDA, input language, target application and whether window context was on. Include expected and actual behavior.
3. For code changes, build on Windows x64 with .NET Framework 4.8 and run the checks described in the README. Add a regression test when possible. Keep both UI languages in sync.
4. State what you tested. Use synthetic data only. Do not include your recordings, dictation history, clipboard contents, private window titles, downloaded binaries or model files.

To report a security issue privately, see [SECURITY.md](SECURITY.md).

## По-русски

Для отчёта об ошибке укажи версию Windows и виджета, язык системы и речи, приложение, CPU или CUDA, состояние контекста окна и шаги для повторения. Приведи ожидаемый и фактический результат на вымышленном примере. Не прикладывай личные записи или содержимое буфера. При изменении кода проверь обе локализации и приложи результаты тестов.
