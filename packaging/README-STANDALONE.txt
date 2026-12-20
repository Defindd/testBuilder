Test Builder — standalone Windows x64
=====================================

Что это
-------
Портативная сборка Test Builder. .NET 8 runtime и NuGet-библиотеки НЕ требуются:
все они уже включены в исполняемые файлы.

Требования
----------
- Windows 10/11 x64.
- Свободное место: около 150 МБ на распаковку и временные файлы.
- Для sample-сценариев с httpbin.org — доступ в интернет.

Запуск UI
---------
Двойной клик по:

    TestBuilder.exe

Это launcher: он задаёт локальные TEMP/TMP и каталог распаковки single-file bundle
в data\, после чего запускает основное приложение app\TestBuilder.UI.exe.
Такой запуск работает и в ограниченных окружениях, где системный %TEMP% недоступен.

Альтернатива:

    start-ui.cmd

Прямой запуск app\TestBuilder.UI.exe без launcher может не сработать, если системный
TEMP закрыт для записи.

Файлы:
- TestBuilder.exe — launcher, запускать двойным кликом;
- app\TestBuilder.UI.exe — payload, обновляется автоматически;
- update.json — настройки автообновления.

CLI-раннер
----------
Из этой папки:

    run-runner.cmd --scenario samples\sample-simple-http.tbtest --output result.xml --format junit --verbose

Или напрямую:

    TestBuilder.Runner.exe --scenario samples\sample-simple-http.tbtest --output result.xml --format junit

Коды выхода:
- 0 — успех;
- 1 — провал шага;
- 2 — ошибка загрузки/формата/экспорта.

Данные
------
Логи UI пишутся в:

    %APPDATA%\TestBuilder\logs\

Временные файлы портативной сборки:

    data\temp\
    data\bundle\

Эти каталоги можно удалить; при следующем запуске они создадутся снова.

Примечания
----------
- Это self-contained single-file сборка; .NET 8 устанавливать не нужно.
- Launcher использует .NET Framework 4.8, встроенный в Windows 10/11.
- Файлы не подписаны. SmartScreen может показать предупреждение:
  это нормально для локально собранного exe.
- Приложение не требует установки. Его можно запускать с флешки,
  из папки пользователя или из любого каталога с правом записи.
- Antivirus может дольше проверять первый запуск single-file exe.
