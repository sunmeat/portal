![Логотип Sunmeat.Portal](https://raw.githubusercontent.com/sunmeat/portal/main/docs/portal.png)

# Sunmeat.Portal

**Any file. Any storage. One gateway.**

Єдиний API .NET для локального, тимчасового та оперативного сховищ. Підтримує потокове копіювання, попередній перегляд синхронізації та резервні копії з перевіркою SHA-256.

[![NuGet](https://img.shields.io/nuget/v/Sunmeat.Portal?label=NuGet)](https://www.nuget.org/packages/Sunmeat.Portal/)
[![CI](https://github.com/sunmeat/portal/actions/workflows/ci.yml/badge.svg)](https://github.com/sunmeat/portal/actions/workflows/ci.yml)
[![MIT](https://img.shields.io/badge/license-MIT-blue)](https://github.com/sunmeat/portal/blob/main/LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Підтримати розробку](https://img.shields.io/badge/Support_development-EA4AAA?logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)

[English](https://github.com/sunmeat/portal/blob/main/README.md)

## Встановлення

Проєкт збирається для .NET 8–11. Версія **1.0.0** доступна на NuGet.

```sh
dotnet add package Sunmeat.Portal --version 1.0.0
```

## Швидкий старт

Приклад синхронізує файл, створює резервну копію та відновлює її до нового сховища.

```csharp
using Sunmeat.Portal;

await using var local = Portal.Temporary();
await using var archive = Portal.Temporary();
await using var workspace = Portal.Memory();

await local.WriteTextAsync("docs/hello.txt", "Hello, Portal!");
var plan = await StorageSync.PreviewAsync(local, workspace);
await StorageSync.ApplyAsync(plan);

var snapshot = await StorageBackup.CreateAsync(workspace, archive);
await StorageBackup.VerifyAsync(archive, snapshot);

await using var restored = Portal.Memory();
await StorageBackup.RestoreAsync(archive, snapshot, restored);
var text = await restored.ReadTextAsync("docs/hello.txt");
Console.WriteLine(text);
return text == "Hello, Portal!" ? 0 : 1;
```

## Сумісність сховищ

| Сховище | Потоки читання | Запис без перезапису за замовчуванням | Каталоги | Нативне переміщення |
| --- | --- | --- | --- | --- |
| Локальне | Так | Так | Так | Так |
| Тимчасове | Так | Так | Так | Так |
| У пам’яті | Так | Так | Так | — |
| Лише читання | Як у джерела | — | Перегляд | — |
| HTTPS | Так | — | — | — |

- `Portal.Local(root)`, `Portal.Temporary()` і `Portal.Memory()` створюють незалежні сховища. Тимчасове видаляє власний каталог після `DisposeAsync`.
- `OpenReadAsync` передає виклику право володіння потоком. `WriteAsync` споживає потік від поточної позиції й залишає його відкритим. Для великих файлів використовуйте ці API або `TransferAsync`.
- Текстові та двійкові зчитування буферизують до 16 МіБ за замовчуванням. `WriteJsonAsync` і `ReadJsonAsync` приймають `JsonTypeInfo<T>`.
- `SearchAsync` шукає за суфіксом, `Sha256Async` обчислює хеш потоком, `FindDuplicatesAsync` групує файли за розміром і хешем.
- `StorageSync.PreviewAsync` тільки читає сховища. `ApplyAsync` копіює відсутні файли, створює каталоги і повідомляє про конфлікти. `skipConflicts: true` пропускає конфлікти.
- `StorageBackup` публікує маніфест останнім. Відновлення перевіряє дані й конфлікти, а для заміни існуючих файлів потребує `overwrite: true`.
- `MountTable` направляє префікси на іменовані сховища. Для DI можна зареєструвати `IPortalStorage` через фабрику контейнера.
- `Portal.Http(baseUri)` читає окремі файли через HTTPS без перенаправлень. `LocalStorage.WatchAsync` повідомляє про зміни у локальному сховищі.

[Архітектура, гарантії та обмеження](https://github.com/sunmeat/portal/blob/main/docs/architecture.md)
[Політика безпеки](https://github.com/sunmeat/portal/blob/main/SECURITY.md)

### FTP та FTPS

Для FTP, явного й неявного FTPS встановіть окремий пакет `Sunmeat.Portal.Ftp`. Типове з’єднання — FTPS із перевіркою сертифіката. Налаштування запису, приклад і обмеження наведено в [посібнику провайдера](https://github.com/sunmeat/portal/blob/main/docs/ftp.md).

## Збірка

```sh
dotnet run --project examples/QuickStart -c Release
dotnet pack src/Sunmeat.Portal/Sunmeat.Portal.csproj -c Release -o artifacts
```

Локальну CLI запускайте з репозиторію командою `dotnet run --project tools/Portal.Cli -- --help`. Доступні перегляд, хешування, копіювання, попередній перегляд синхронізації, створення, перевірка й відновлення резервних копій.

## Екосистема Sunmeat

Незалежні бібліотеки .NET зі спільною філософією: простий API, модульність і відкритий код.

| Бібліотека | Призначення | NuGet / Статус |
| --- | --- | --- |
| [Sunmeat.Prism](https://github.com/sunmeat/prism) | Серіалізація та перетворення форматів | [NuGet](https://www.nuget.org/packages/Sunmeat.Prism) |
| [Sunmeat.Pulse](https://github.com/sunmeat/pulse) | Структуроване логування | [NuGet](https://www.nuget.org/packages/Sunmeat.Pulse) |
| [Sunmeat.Nexus](https://github.com/sunmeat/nexus) | HTTP-запити та взаємодія з API | [NuGet](https://www.nuget.org/packages/Sunmeat.Nexus) |
| [Sunmeat.Lens](https://github.com/sunmeat/lens) | Аналіз коду та візуалізація архітектури | [NuGet](https://www.nuget.org/packages/Sunmeat.Lens) · [Roslyn](https://www.nuget.org/packages/Sunmeat.Lens.Roslyn) · [Raster](https://www.nuget.org/packages/Sunmeat.Lens.Raster) |
| [Sunmeat.Guard](https://github.com/sunmeat/guard) | Валідація та перевірка аргументів | [NuGet](https://www.nuget.org/packages/Sunmeat.Guard) |
| [Sunmeat.Diff](https://github.com/sunmeat/diff) | Порівняння даних і патчі | [NuGet](https://www.nuget.org/packages/Sunmeat.Diff) |
| [Sunmeat.Morph](https://github.com/sunmeat/morph) | Зіставлення та перетворення об’єктів | [NuGet](https://www.nuget.org/packages/Sunmeat.Morph) |
| [Sunmeat.Forge](https://github.com/sunmeat/forge) | Синтетичні та тестові дані | [NuGet](https://www.nuget.org/packages/Sunmeat.Forge) |
| [Sunmeat.Signal](https://github.com/sunmeat/signal) | Багатоканальні сповіщення | [NuGet](https://www.nuget.org/packages/Sunmeat.Signal) · [Extensions.DependencyInjection](https://www.nuget.org/packages/Sunmeat.Signal.Extensions.DependencyInjection) |
| [Sunmeat.Vault](https://github.com/sunmeat/vault) | Криптографія та зберігання секретів | [NuGet](https://www.nuget.org/packages/Sunmeat.Vault) |
| [Sunmeat.Portal](https://github.com/sunmeat/portal) **(цей проєкт)** | Файлові системи, сховища та резервні копії | [NuGet](https://www.nuget.org/packages/Sunmeat.Portal/) |
| [Sunmeat.Scribe](https://github.com/sunmeat/scribe) | Створення та обробка документів | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Scribe/1.0.0) |
| [Sunmeat.Flux](https://github.com/sunmeat/flux) | Внутрішньопроцесний Mediator, CQRS та Event Bus | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Flux/) |
| [Sunmeat.Synapse](https://github.com/sunmeat/synapse) | Єдиний API для хмарних і локальних ШІ-моделей, маршрутизація та контроль витрат | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Synapse/) |

[Усі опубліковані пакети](https://www.nuget.org/profiles/sunmeat) · [Сайт екосистеми](https://sunmeat.dev/dotnet)

---

## ❤️ Підтримайте проєкт

Sunmeat.Portal – безкоштовне програмне забезпечення
з відкритим вихідним кодом, яке створює та підтримує
незалежний розробник.

Якщо Portal заощаджує ваш час, спрощує роботу
з файлами або допомагає створювати надійні системи
зберігання даних, ви можете підтримати
його подальший розвиток.

Створення та підтримка безкоштовних інструментів
для розробників потребують часу, зусиль,
допитливості та ресурсів.

Ваша підтримка допомагає фінансувати:

- Нові сховища та хмарні інтеграції.
- Надійне передавання й синхронізацію файлів.
- Покращення резервного копіювання та відновлення.
- Покращення безпеки й автоматизовані тести.
- Оптимізацію продуктивності.
- Документацію та практичні приклади.
- Хмарну інфраструктуру й тестування сховищ.
- Довгострокову підтримку та сумісність.
- Інструменти розробки й підписки на сервіси
  штучного інтелекту, зокрема ChatGPT.
- Нові відкриті .NET-бібліотеки для спільноти.

Кожен внесок, незалежно від його розміру,
має значення.

Навіть невеликий донат може допомогти перетворити
наступну ідею на ще один безкоштовний інструмент
для розробників.

Якщо ця бібліотека заощадила вам годину,
ви можете допомогти розробникові створити наступну.

[![Підтримати розробку](https://img.shields.io/badge/Support_development-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)
[![Patreon](https://img.shields.io/badge/Patreon-000000?style=for-the-badge&logo=patreon&logoColor=white)](https://www.patreon.com/sunmeat)
[![Monobank](https://img.shields.io/badge/Monobank-181717?style=for-the-badge&logoColor=white)](https://send.monobank.ua/2YRyvEGWAn)
[![Зірка на GitHub](https://img.shields.io/badge/Star_on_GitHub-181717?style=for-the-badge&logo=github&logoColor=white)](https://github.com/sunmeat/portal)
[![Сайт розробника](https://img.shields.io/badge/sunmeat.dev-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://sunmeat.dev/)


Фінансова підтримка є цілком добровільною.
Усі можливості бібліотеки залишаються безкоштовними
та відкритими.

Сторонні провайдери сховищ можуть окремо
стягувати плату за свої послуги.

Ви також можете підтримати проєкт, поставивши зірочку
на GitHub, повідомивши про помилки, долучившись
до розробки або розповівши про Portal іншим розробникам.


---

**Створено з допитливістю. Відкрито для спільноти.**

Copyright © 2026 Oleksandr Zahoruiko · [sunmeat.dev](https://sunmeat.dev/)
