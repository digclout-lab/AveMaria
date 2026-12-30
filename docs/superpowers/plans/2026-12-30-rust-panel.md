# Rust Panel Implementation Plan

**Goal:** Локальна вебпанель для серверів Rust.
**Architecture:** ASP.NET Core minimal API + статичний фронтенд без збірки. `ServerManager` тримає `ServerInstance` на кожен сервер; процес обмежує `JobObject`.
**Tech Stack:** .NET 11, xUnit, vanilla JS.
**Spec:** ../specs/2026-12-30-rust-panel-design.md
**Execution:** нативно в одній сесії.

## Global Constraints
- Лише Windows, лише `127.0.0.1`. Інтерфейс українською. Без сторонніх пакетів у самій панелі.

## Review Focus
- Два сервери з однаковим портом: відмова зі зрозумілим текстом.
- Імʼя плагіна з `..\`: відмова.
- `quit` у консолі: це зупинка, а не збій.
- Панель перезапущено, поки сервер працює: сервер знову видно.
- Перевищено памʼять: сервер падає, причина видна в консолі.

## Tasks
- [x] 1. `Models.cs`, `Rules.cs`, `ConfigStore.cs`: перевірка полів, конфлікти портів, попередження ресурсів. Тести: `RulesTests`.
- [x] 2. `JobObject.cs`: `Apply(Process, ulong affinity, long bytes)`. Тест: реальний процес отримує affinity і падає на ліміті памʼяті.
- [x] 3. `RconClient.cs`, `ServerInstance.cs`, `ServerManager.cs`. Тести з `tests/FakeRust` (імітація RustDedicated): старт, команда, зупинка, збій, повторне підключення.
- [x] 4. `SteamCmd.cs`, `Mods.cs`: Oxide і плагіни. Тести: `ModsTests`.
- [x] 5. `Auth.cs`, `Program.cs`: API, пароль, захист від CSRF.
- [x] 6. `wwwroot/`: інтерфейс. Перевірка в браузері.
- [x] 7. `start.cmd`, `README.md`.
