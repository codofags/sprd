# Spore Ship Creator — brief для независимого ревью (MM3.12)

## Цель

Провести технический аудит текущего исходного кода и ответить на два вопроса:

1. Почему, по сообщению пользователя, **Interceptor / seed 0** — единственный архетип, который сейчас генерируется без ошибки, и почему его силуэт выглядит странно?
2. Почему другие архетипы не проходят Geometry/Assembly Gate? На приложенном примере **Heavy Hauler / seed 0** генерация завершается `GeometryBuildFailed`.

## Наблюдения со скриншотов

**Рабочий случай — Interceptor**
- Unity target: 2021.3 LTS; archetype `Interceptor`; seed `0`; palette `spore-organic`.
- UI сообщает: `parts 1`, `rendered geometry parts 1`.
- Счётчики: `4924 vertices`, `14748 edges`, `9826 faces`, `29532 render indices`.
- Генерация завершается, но корабль визуально выглядит непропорционально/неубедительно. Проверьте геометрию с нескольких ортографических ракурсов, а не только перспективный скриншот.
- Скриншот: `Review/Interceptor_SceneView_Seed0.webp`.

**Неуспешный случай — Heavy Hauler**
- Archetype `Heavy Hauler`; seed `0`; palette `spore-organic`.
- Основной отказ:
  ```text
  ModuleGeometryBuildFailed [skeleton.multi-station]
  Span 'body.mid.aft' failed to connect both Branch stations:
  No globally collision-free pair of endpoint correspondences
  for Branch-to-Branch span 'body.mid.aft'.
  ```
- Запрошенный clearance: `0.05`; в диагностике присутствуют измерения ниже порога (около `0.04692`, `0.03417`, `0.03329`) и sweep self-intersection diagnostics, включая `Triangle self-intersections=32`.
- Скриншот: `Review/HeavyHauler_GeometryBuildFailed.webp`.
- Сценарий `Outer To Hole Bridge` в верхней части окна — отдельный успешный MM3 test preview, он не подтверждает успешную генерацию Heavy Hauler.

## Что проверить

1. Проследить pipeline `ArchetypePlanner → SkeletonGraph/stations → sweep/junction assembly → HalfEdgeMesh → RenderMeshData → Unity Mesh`.
2. Для Interceptor проверить координаты и пропорции корпуса, секций, крыльев и узлов; оси и локальные базисы; разрывы между модулями; winding/normals/tangents; affine transforms и соответствие canonical mesh итоговому render mesh. Отделить дефект генерации от дефекта визуализации/ракурса.
3. Для Heavy Hauler исследовать `body.mid.aft`: формирование Branch stations, все endpoint correspondences, clearance и причины sweep self-intersections. Не ограничиваться одним seed при формировании общей матрицы архетипов.
4. Проверить MM3.12 face selection/arrangement как диагностический read-only инструмент. Не смешивать его с 3D Boolean или заменой исходного mesh.
5. Вернуть приоритизированные findings: **файл + метод/тип + первопричина + последствия + предлагаемая коррекция + regression tests**. Отдельно перечислить реально выполненные compile/test проверки.

## Неизменяемые ограничения

- Unity `2021.3 LTS`; детерминированная генерация через `SeedContext`; без `UnityEngine.Random`.
- Не использовать отрицательный `Transform.localScale`.
- Не ослаблять clearance, penetration, self-intersection, manifold и assembly validators ради прохождения.
- Не добавлять epsilon/snap/flatten в exact MM2/MM3 geometry.
- Диагностический preview не должен менять исходный ShipDocument или Mesh.

## Состав и статус пакета

Архив содержит актуальный source snapshot на базе **MM3.12**: `Runtime/`, `Editor/`, `Tests/Runtime/`, `Docs/`, `.meta`, asmdef и два пользовательских скриншота. Контрольная точка MM3.12 описывает ограничения и статусы этапов; не считать весь MM3 набор прошедшим полную регрессию без запуска тестов.

В исходном `Assets(1).zip` обнаружены три Playwright E2E-теста веб-приложения (acts/auth/catalog picker), не относящиеся к Unity-модулю. Они исключены из review bundle. Все 268 C#-файлов и их `.meta` из source snapshot сохранены; 7 asmdef входят в архив.

Это исходники модуля, **не полный Unity project**: `ProjectSettings/`, `Packages/manifest.json`, `Library/`, сцены и отдельные пользовательские assets не включены.
