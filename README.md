# Координация инженерных сетей — Revit 2023

Текущая версия сборки исходников — **0.1.31**. Исправления код-ревью находятся в рабочей ветке release/0.1.20; название ветки историческое. Исправления ещё не опубликованы как новый RELEASE.

Плагин проверяет реальные Solid инженерных систем по секциям и этажам, показывает коллизии и полноту проверки. Ошибка геометрии остаётся «Не проверено». Общие исключения хранятся в модели; для передачи коллегам нужно сохранить и синхронизировать проект.

[Опубликованный ZIP](https://github.com/elinaGMEX/RevitCollisionDetection/releases/latest/download/RevitCollisionDetection-Revit2023.zip) · [История изменений](CHANGELOG.md) · [Статус ревью](docs/REVIEW-0.1.20-FIXES.md)

## Установка

Закройте Revit после сохранения рабочих моделей, распакуйте ZIP и запустите Install.cmd. Опубликованный архив может отставать от исходников этой ветки.

DEV/RELEASE-доставка с постоянным загрузчиком создаётся через scripts/Build-Delivery.ps1. Новые комплекты обновления требуют подписи издателя. Инструкция по ключам — [docs/UPDATES.md](docs/UPDATES.md).

## Разработка и проверки

Windows, Revit 2023, .NET Framework 4.8. Существующая сборка через Framework-компилятор:

~~~powershell
./src/SectionCheck/build.ps1
./scripts/Test-All.ps1
./scripts/Build-Package.ps1
~~~

Также доступны SDK-проекты с C# 5 и закреплёнными пакетами Revit API 2023.0.1:

~~~powershell
dotnet build src/SectionCheck/SectionCheck.csproj
dotnet build src/SectionCheck.Loader/SectionCheck.Loader.csproj
~~~

Результаты сборки, тестовые модели и отчёты не включаются в Git. CI проверяет main и release/**. Интерактивная проверка Solid и связанных моделей описана в [docs/TESTING.md](docs/TESTING.md).

Автоматические JSON/HTML-отчёты сохраняются до 30 дней, максимум 200 запусков. Именованные экспорты и снимки latest-* не очищаются автоматически.

Документы RELEASE, VALIDATION и ACCEPTANCE сохраняются как исторические свидетельства; текущий статус определяется CHANGELOG и документом ревью.
