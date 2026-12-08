# Этап 4.2b: ACM/HDR и GUI-диагностика

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

Выполнен только точечный проход 4.2b. Превью 4.2a принято пользователем и не изменено. Остановка перед 4.3: Python не удалён, Desktop 1.18.0 не заменён, публикаций нет. Автоматические проверки завершены; визуальное принятие нового EXE при ACM ожидается от пользователя.

## Причина зернистости и исправление

Общий слой обеих поверхностей: `ui/HaloBattery.Settings/ShellSurfaceGrain.cs`, `GrainOpacity=.02`, Composition container + штатный `NoiseAsset_256x256_PNG.png`. Он формировал собственный 8-bit premultiplied слой A=5/255. Подтверждённый пользователем диагноз усиления в линейном scRGB не исследовался повторно. Под ним уже работает `DesktopAcrylicController` в неизменённом ShellSurfaceMaterial.cs.

Для сохранения SDR оставлены тот же asset 256 px, .02, nearest tiling и клип. При ACM/WCG/HDR собственная непрозрачность 0, системный Acrylic остаётся. Неизвестный режим/ошибка API и ожидание запроса тоже дают0, чтобы не вспыхивал усиленный шум. Граница, радиус, тень, цвета, анимация и hit-testing не менялись.

Новый AdvancedColorMonitor использует LibraryImport user32 CCD/monitor APIs. MonitorFromWindow/GetMonitorInfoW сопоставляются с active source names QueryDisplayConfig, а AdvancedColorInfo2(type15) - с соответствующим target LUID/id. Fallback Info1(type9) учитывает enabled/enforced-WCG; одна поддержка HDR без активного режима не отключает SDR. ABI сверен с SDK 10.0.26100.0: header=20, Info1=32, Info2=36, path=72, mode=64, source-name=84. Три ограниченных повтора при изменении буфера, ограничения на выделение памяти, Unknown при ошибочном/неоднозначном ответе, безопасная обработка cloned targets.

Уже доступные UI DisplayInformation.AdvancedColorInfoChanged/ColorProfileChanged и ContentIslandEnvironment.StateChanged/SettingChanged обновляют режим/монитор. Фоновый worker объединяет запросы, поколения отбрасывают старый ответ и callbacks после закрытия. Подписки и DisplayInformation.Dispose освобождаются на UI-потоке. Нет таймера, новых HWND/GDI-объектов, await запроса перед открытием или изменения настроек дисплея.

Фактический результат живого запуска на текущем мониторе:

```text
Shell grain own-opacity=0 color=Wcg source=AdvancedColorInfo2:WCG error=0
```

В обеих поверхностях SDKasset загрузился256x256, effectiveOpacity0, AcrylicActive=true. SDR/ACM/HDR, смена монитора, старый API, ошибки и гонки закрытия покрыты подставным backend/очередями. Системные ACM/HDR-переключатели при проверке не изменялись; все физические комбинации мониторов не заявляются проверенными.

## GUI-диагностика

TrayApplication.WriteDiagnostics больше не передаёт false-HID/Phase2 заглушку. На UI-потоке фиксируются текущие отображаемые статусы (с прежним удержанием UI-устройств), config/settings, история/ETA, тема/размер иконки, отключённые типы, status path, fullscreen/held notifications и фактические lifecycle events. Здесь нет дискового/nativeHID I/O.

Coordinator сохраняет строки диагностики после завершившегося обычного poll или в синхронном callback фонового производителя. Незавершённый timed-out poll не читается. Immutable массивы кэшируются при публикации, а не копируются при каждом UI snapshot; следующий poll не меняет старый снимок. Допуски, backoff, timeout, leases и dedup алгоритмы не изменены.

LiveDiagnosticsWriter объединяет повторные запросы и фиксирует изменяемые коллекции до worker. На пуле выполняются реальное hid.Enumerate (без OpenPath и повторного poll), форматирование прежним DiagnosticsReport, чтение последних 120 строк реального лога, UTF-8 noBOM запись во временный файл и атомарная замена. Ошибки отсутствующей библиотеки отличаются от ошибки перечисления. Отмена/Dispose предотвращают продолжение после заблокированного enumerate без ожидания UI; сообщения об ошибке возвращаются через UI dispatch. Узкое кооперативное окно непосредственно перед уже начатым File.Move/Process.Start остаётся: системная операция в середине не прерывается, но файл заменяется только целиком валидным отчётом.

Formatter DiagnosticsReport.cs и Program.cs побайтово неизменны. Сохранены шапка Halo Battery v2.0.0 и все шесть запрошенных секций: Poll result, Battery history (time left), Icon colour, Protocol details, All HID devices, Recent log entries. Метка собственного логгера [Phase2] заменена нейтральной [Tray]; содержимое исторических пользовательских логов не редактируется.

## Сборка, тесты, NativeAOT

| Проверка | Результат |
|---|---|
| `dotnet build HaloBattery.sln --configuration Release` | 0 errors / 0 warnings, 37.48 s |
| `dotnet test HaloBattery.sln --no-build --configuration Release --settings <evidence>/native-accounting.runsettings` | 3 894 passed / 0 failed / 0 skipped, 87 s |
| TRX multiset baseline | Все 3 853 прежних случая сохранены; +41 новый: 29 noise, 12 diagnostics |
| Golden | 28 659 / 28 659 уникальных, оба порядка, 0 pending; фактический вывод двух итоговых тестов сохранён |
| Чистый NativeAOT | 0 errors / 0 warnings, нет IL2xxx/IL3xxx, нет CoreCLR/clrjit в payload и headless процессе |
| HID binding | HALOBATTERY_HIDAPI_PATH удалён; использована штатная repositoryDLL; источник/publish/фактически загруженный модуль совпадают |
| Core/Tray | Без WindowsAppSDK/UseWinUI напрямую и в transitive graphs Release/AOT |

```text
HaloBattery.exe SHA-256: C550D1A051372D4BC23F0CB489C4D75D6F8006F58CA35411AD87CEF03BD826D3
hidapi.dll SHA-256:      73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Первая попытка компиляции выявила проекцию IClosable: Close() недоступен в C#, исправлен только на Dispose(). Архив попытки сохранён; все финальные проверки выполнены после коррекции. После успешного полного набора 617 production inputs не менялись. Ни старые тесты, ни corpus, ни package/lock/project файлы не исправлялись ради зелёного результата.

## Фактический NativeAOT probe

Exit 0, 1.48s, 22HID-интерфейсов, 4статуса, ошибок 0. Шапка Halo Battery v2.0.0. Путь реально загруженной DLL и SHA подтверждены module snapshots. XAML/CoreCLR/clrjit не загружены. Перед запуском других HaloBattery-процессов не было; пользовательские приложения не завершались.

| Устройство | Заряд | Online | Charging | Source |
|---|---|---|---|---|
| WLmouse Beast X Max | 54% | True | False | wlmouse |
| 1MORE HQ60 | 100% | True | False | bluetooth |
| Flow100@Lofree | 81% | True | False | bluetooth |
| S24+ | 77% | True | False | phone_link |

Это свежие показания этой сборки. Полный необрезанный JSON: `D:\Ai\Codex\2026-12-05\halobattery-acm-diagnostics/native-probe.json`; доказательства модулей: native-probe-receipt.json. GameSir/G502 сейчас не представлены в Poll result; дополнительные пробуждения/повторные прогоны не требовались текущим заданием.

## Живая проверка точного NativeAOT EXE

Запущен publish-final/HaloBattery.exe, SHA совпадает. Через существующий opt-in demo named-pipe API без захвата мыши и без отдельного проверочного окна открыты обе реальные поверхности. Сохранены day.png/menu.png и полные диагностические snapshots. Устройства Demo синтетические, HID inventory реальный. Неактивирующий menu-pixels режим использован для проверки ресурса меню: Windows не выдаёт синтетическому callback право foreground-активации. Эта проверка не заменяет физический ПКМ пользователя.

Реальный menu action Diagnostics записал файл с версиями/секциями, текущей Synthetic provider diagnostic и настоящими VID/PID. Вызов UI вернулся за 4.6 ms, файл записан асинхронно. Выполнены ещё 8 циклов flyout/menu open/close: GDI 332 -> 332, USER 148 -> 151 (плато в циклах 3-8). Kernel handles 1101 -> 1211; короткий прогон не доказывает долгосрочную ограниченность kernel handles/COM. Все счётчики приведены без сокрытия в resource-counts.json. Подписки/late-callback disposal покрыты тестами; это не суточный soak. Demo закрыта штатным Exit, код 0; обычный viewer диагностики вызывается как при реальном действии пользователя.

Две первые попытки harness сохранены: первая остановилась на недоступном в shipping WGCcapture, вторая - на ожидаемом dismiss синтетически неактивированного меню. Исправлен только внешний сценарий (desktop capture и существующий menu-pixels), EXE/production/test исходники не менялись и не пересобирались. Финальный bounded run PASS.

## Границы и файлы

Все 311 защищённых файлов, 167 Python, 24 Wave 2 JSON, 98 провайдеров + Registry, весь native/hidapi, принятое превью и project/lock files неизменны. Из 366 замороженных shell-файлов изменён только разрешённый ShellSurfaceGrain.cs; остальные 365 сохранены. Ни инсталлятора, ни Desktop/installed замены, ни push/tag/release/Phase4.3.

- `src/HaloBattery.Core/Scheduling/PollingCoordinator.cs`
- `src/HaloBattery.Tray/Shell/TrayApplication.cs`
- `src/HaloBattery.Tray/Diagnostics/LiveDiagnosticsWriter.cs`
- `src/HaloBattery.Tray/Shell/AdvancedColorMonitor.cs`
- `ui/HaloBattery.Settings/ShellSurfaceGrain.cs`
- `tests/HaloBattery.Tests/AdvancedColorNoiseTests.cs`
- `tests/HaloBattery.Tests/LiveDiagnosticsRegressionTests.cs`
- `MIGRATION_HANDOFF.md`
- `MIGRATION_STATUS.md`
- `CHANGELOG.md`
- `docs/migration/phase4-stage2b-acm-diagnostics.md`

## Ручной запуск и остановка

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-acm-diagnostics\publish-final\HaloBattery.exe' `
  --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-acm-diagnostics\manual-profile' --verbose
```

Проверить при включённом ACM внешний вид обоих шумовых слоёв, затем переключение цветового режима/перенос при наличии второго монитора. Открыть Diagnostics из трея и сравнить текущие устройства. Не запускать одновременно Desktop1.18 и эту обычную копию для опроса. Остановка перед 4.3; окончательное визуальное принятие нового EXE ожидается от пользователя.
