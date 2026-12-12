# Конфигурация

Описание параметров файла settings.json установленного плагина.

```text
НАСТРОЙКИ 0.1.6
Существующий settings.json сохраняется при обновлении. Новые поля имеют значения по умолчанию.
Все расстояния в мм; объёмы в мм³; координаты — внутренние основной модели.

UseGridSectionBounds=true — определять XY по секционным осям; false — прежний режим полигонов/помещений.
SectionGridNamePattern="^[СC]{section}/[^/]+$" — шаблон секционных осей.
{section} заменяется точным номером секции; С и C поддерживаются в кириллице/латинице.
Пробелы и невидимые форматирующие символы в именах очищаются при сопоставлении.
GridAgreementToleranceMm=1 — допуск положения одноимённых осей в связанных моделях.
GridBoundaryRules — правила для сложного контура, оси перечисляются последовательно по периметру:
[{
  "Model": "<Model из JSON отчёта либо null>",
  "Section": "11",
  "BoundaryAxes": ["С11/1", "С11/А", "С11/2", "С11/Б"]
}]
Соседние оси должны пересекаться; самопересечение контура не допускается.
Координаты перечитываются из актуальных осей при каждом запуске.

SelectedLevelKeys=[] и CheckAllFloors=false — подвал для запуска через API/настройки.
CheckAllFloors=true — заново собрать все этажи. Интерфейс всегда начинает с подвала
и передаёт выбранный этаж либо «Все этажи» только на конкретный запуск.
Scopes: Model, Section, LevelKey, PolygonMm, MinZMm, MaxZMm — прежние ручные контуры.
Без LevelKey запись относится к подвалу; используются при UseGridSectionBounds=false.

Exclusions: Model, Section, A, B (полные ключи элементов), Reason.
RequiredGroups: Водопровод, Канализация, Отопление, Кабельные лотки, Воздуховоды.
CheckPhaseName=null — последняя стадия документа либо точное имя стадии.
IncludeNestedOverlayModels=false — стандартное поведение Revit для вложенных Overlay.
VolumeToleranceMm3=0.01; ContactToleranceMm=0.01; ConnectionZoneLengthMm=2 — минимальная зона,
а реальная посадка соединения определяется по коннекторам и геометрии.
BasementPlanPattern, BasementSummaryPlanPattern, BasementSummaryPlanName — правила выбора планов.
VisualizationZoomHalfSizeMm=1000 — половина окна приближения.
FireCollarNamePattern, HostPipeParameters, MountingAxisToleranceMm и StandardMountings
определяют подтверждённый монтаж противопожарной муфты на свою трубу.
```
