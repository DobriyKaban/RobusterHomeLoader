using Avalonia;

namespace Robuster.App.Services;

public static class Loc
{
    public const string Russian = "ru";
    public const string English = "en";

    private static readonly Dictionary<string, (string Ru, string En)> Strings = new()
    {
        ["nav.home"] = ("Главная", "Home"),
        ["nav.servers"] = ("Серверы", "Servers"),
        ["nav.direct"] = ("По адресу", "Direct"),
        ["nav.packs"] = ("Ресурс-паки", "Resource packs"),
        ["nav.mods"] = ("Модификации", "Mods"),
        ["nav.mods.short"] = ("Патчи", "Mods"),
        ["nav.accounts"] = ("Аккаунты", "Accounts"),
        ["nav.tools"] = ("Инструменты", "Tools"),
        ["nav.tools.short"] = ("Tools", "Tools"),
        ["nav.console"] = ("Консоль", "Console"),
        ["nav.settings"] = ("Настройки", "Settings"),
        ["section.game"] = ("Игра", "Game"),
        ["section.style"] = ("Оформление и моды", "Styling & mods"),
        ["section.launcher"] = ("Лаунчер", "Launcher"),
        ["section.extensions"] = ("Расширения", "Extensions"),
        ["home.title"] = ("Главная", "Home"),
        ["home.subtitle"] = ("Избранные станции, недавние серверы и быстрый коннект.", "Favorite stations, recent servers and quick connect."),
        ["home.refresh"] = ("Обновить", "Refresh"),
        ["home.favorites"] = ("Избранные серверы", "Favorite servers"),
        ["home.favoritesHint"] = ("Список обновляется автоматически каждые пару минут.", "This list refreshes automatically every couple of minutes."),
        ["home.favRemove"] = ("Убрать из избранного", "Remove from favorites"),
        ["home.details"] = ("Подробности о сервере", "Server details"),
        ["home.connect"] = ("Подключиться", "Connect"),
        ["home.check"] = ("Проверить", "Check"),
        ["home.play"] = ("Играть", "Play"),
        ["home.localhost"] = ("Вставить localhost", "Insert localhost"),
        ["home.quickconnect"] = ("Быстрое подключение", "Quick connect"),
        ["home.loading"] = ("Загружаем избранное…", "Loading favorites…"),
        ["home.emptyTitle"] = ("В избранном пока пусто", "No favorites yet"),
        ["home.emptyText"] = ("Нажмите на звёздочку рядом с сервером на вкладке «Серверы» — он появится здесь.", "Star a server on the Servers tab and it will appear here."),
        ["home.openServers"] = ("Открыть серверы", "Open servers"),
        ["home.retry"] = ("Повторить", "Retry"),
        ["home.history"] = ("Недавние серверы", "Recent servers"),
        ["home.historyEmpty"] = ("Здесь появятся серверы, в которые вы играли.", "Servers you play will appear here."),
        ["home.custom"] = ("Свои серверы", "Custom servers"),
        ["home.customHint"] = ("Добавьте сервер по адресу — он всегда будет под рукой.", "Add a server by address — always at hand."),
        ["home.customName"] = ("Название", "Name"),
        ["home.customAddress"] = ("Адрес (ss14://host:1212)", "Address (ss14://host:1212)"),
        ["home.add"] = ("Добавить", "Add"),
        ["home.customBadAddress"] = ("Введите корректный адрес вида ss14://host:1212", "Enter a valid address like ss14://host:1212"),
        ["home.customDuplicate"] = ("Сервер с таким адресом уже добавлен", "A server with this address already exists"),
        ["home.customRemove"] = ("Удалить", "Delete"),
        ["settings.title"] = ("Настройки", "Settings"),
        ["settings.subtitle"] = ("Файлы лаунчера, оформление и обслуживание.", "Launcher files, appearance and maintenance."),
        ["settings.tabGeneral"] = ("Основные", "General"),
        ["settings.tabGame"] = ("Игра", "Game"),
        ["settings.tabSecurity"] = ("Безопасность", "Security"),
        ["settings.tabUpdates"] = ("Обновления", "Updates"),
        ["settings.tabLogging"] = ("Логирование", "Logging"),
        ["settings.tabGuest"] = ("Гость", "Guest"),
        ["settings.tabMisc"] = ("Разное", "Misc"),
        ["settings.tabDev"] = ("[DEV]", "[DEV]"),
        ["settings.assistant"] = ("ИИ-помощник", "AI assistant"),
        ["settings.assistant.note"] = ("Кнопка «Роби» в углу окна. Помощник отвечает только на вопросы о лаунчере.", "The Robbie button in the corner. The assistant only answers questions about the launcher."),
        ["settings.assistant.toggle"] = ("Показывать помощника", "Show assistant"),
        ["settings.tabContent"] = ("Контент", "Content"),
        ["settings.content.profile"] = ("Профиль контента", "Content profile"),
        ["settings.content.cleanOrphans"] = ("Удалить осиротевших", "Clean orphaned blobs"),
        ["settings.content.orphanConfirm"] = ("Удалить блобы контента, на которые не ссылается ни одна версия?", "Delete content blobs not referenced by any version?"),
        ["settings.engines.title"] = ("Движки Robust", "Robust engines"),
        ["settings.engines.delete"] = ("Удалить движок", "Delete engine"),
        ["settings.engines.clearAll"] = ("Удалить все движки", "Delete all engines"),
        ["settings.engines.confirmAll"] = ("Удалить все скачанные версии движков?", "Delete all downloaded engine versions?"),
        ["settings.engines.empty"] = ("Движки ещё не скачаны.", "No engines downloaded yet."),
        ["settings.tabTheme"] = ("Темы", "Themes"),
        ["settings.language"] = ("Язык интерфейса", "Interface language"),
        ["settings.storage"] = ("Хранилище", "Storage"),
        ["settings.storageNote"] = ("Лаунчер хранит профили отдельно от загруженных файлов игры.", "The launcher keeps profiles separate from downloaded game files."),
        ["settings.userData"] = ("Данные пользователя", "User data"),
        ["settings.engines"] = ("Движки игры", "Game engines"),
        ["settings.logs"] = ("Журналы", "Logs"),
        ["settings.open"] = ("Открыть", "Open"),
        ["settings.cache"] = ("Кэш серверов", "Server cache"),
        ["settings.cacheDesc"] = ("Загруженные сборки и файлы контента. После очистки лаунчер скачает их заново при подключении.", "Downloaded builds and content files. The launcher will re-download them after cleanup."),
        ["settings.cacheNote"] = ("Аккаунты, моды и ресурс-паки не затрагиваются.", "Accounts, mods and resource packs are not affected."),
        ["settings.clearCache"] = ("Очистить кэш", "Clear cache"),
        ["settings.cacheConfirmTitle"] = ("Удалить загруженный контент серверов?", "Delete downloaded server content?"),
        ["settings.cacheConfirmText"] = ("Закройте игру перед очисткой. Файлы потребуется скачать заново.", "Close the game before cleaning. Files will be downloaded again."),
        ["settings.deleteCache"] = ("Удалить кэш", "Delete cache"),
        ["settings.cancel"] = ("Отмена", "Cancel"),
        ["settings.theme.accent"] = ("Акцентный цвет", "Accent color"),
        ["settings.theme.background"] = ("Цвет фона интерфейса", "UI background color"),
        ["settings.theme.soul"] = ("Цвет свечения фона", "Ambient glow color"),
        ["settings.theme.soulOpacity"] = ("Яркость свечения", "Glow brightness"),
        ["settings.theme.presets"] = ("Готовые палитры", "Presets"),
        ["settings.theme.reset"] = ("Сбросить тему", "Reset theme"),
        ["settings.theme.hint"] = ("Изменения применяются сразу и сохраняются автоматически.", "Changes apply instantly and save automatically."),
        ["settings.extensionsNote"] = ("Разделы настроек, добавленные дополнениями лаунчера.", "Settings sections contributed by launcher addons."),
        ["settings.theme.export"] = ("Экспортировать тему", "Export theme"),
        ["tools.addonCommands"] = ("Команды дополнений", "Addon commands"),
        ["mods.tab.patches"] = ("Патчи", "Patches"),
        ["mods.tab.packs"] = ("Ресурс-паки", "Resource Packs"),
        ["mods.tab.addons"] = ("Аддоны", "Addons"),
        ["addons.title"] = ("Аддоны лаунчера", "Launcher addons"),
        ["addons.folder"] = ("Папка", "Folder"),
        ["addons.rescan"] = ("Пересканировать", "Rescan"),
        ["addons.hint"] = ("Аддоны расширяют сам лаунчер. Включение и отключение применяются сразу, без перезапуска. Новые DLL подхватываются кнопкой «Пересканировать»; заменённый файл требует перезапуска лаунчера.", "Addons extend the launcher itself. Enabling and disabling apply immediately without a restart. New DLLs are picked up by Rescan; a replaced file needs a launcher restart."),
        ["addons.emptyTitle"] = ("Аддонов пока нет", "No addons yet"),
        ["addons.emptyText"] = ("Положите DLL аддона в папку addons и нажмите «Пересканировать».", "Drop an addon DLL into the addons folder and press Rescan."),
        ["addons.openFolder"] = ("Открыть папку аддонов", "Open addons folder"),
        ["tools.title"] = ("Инструменты", "Tools"),
        ["tools.subtitle"] = ("Встроенные инструменты лаунчера.", "Built-in launcher tools."),
        ["tools.content.name"] = ("Content Decompile", "Content Decompile"),
        ["tools.content.desc"] = ("Просмотр и экспорт скачанного контента серверов: спрайты, прототипы, звуки.", "Browse and export downloaded server content: sprites, prototypes, audio."),
        ["tools.proxy.name"] = ("Прокси", "Proxy"),
        ["tools.proxy.desc"] = ("Скачивание движка и контента через HTTP или SOCKS5, если сервер недоступен с твоего IP.", "Download the engine and server content through HTTP or SOCKS5 when the server is blocked on your IP."),
        ["tools.versions"] = ("Версии контента", "Content versions"),
        ["tools.files"] = ("Файлы", "Files"),
        ["tools.search"] = ("Поиск по пути…", "Search by path…"),
        ["tools.all"] = ("Все", "All"),
        ["tools.openTool"] = ("Открыть", "Open"),
        ["tools.back"] = ("Назад", "Back"),
        ["tools.available"] = ("Доступные инструменты", "Available tools"),
        ["tools.source"] = ("База контента", "Content database"),
        ["tools.preview"] = ("Предпросмотр", "Preview"),
        ["tools.exportFile"] = ("Экспорт файла", "Export file"),
        ["tools.exportVersion"] = ("Экспортировать версию", "Export version"),
        ["tools.noPreview"] = ("Предпросмотр для этого формата недоступен.", "No preview available for this format."),
        ["tools.empty"] = ("Скачанного контента пока нет. Подключитесь к серверу — файлы появятся здесь.", "No downloaded content yet. Connect to a server and files will appear here."),
        ["tools.exporting"] = ("Экспортируем файлы…", "Exporting files…"),
        ["tools.exportDone"] = ("Готово: файлы экспортированы в выбранную папку.", "Done: files exported to the selected folder."),
        ["tools.exportFailed"] = ("Не удалось выполнить экспорт.", "Export failed."),
        ["tools.diff"] = ("Diff", "Diff"),
        ["tools.diffTitle"] = ("Сравнение версий", "Compare versions"),
        ["tools.runDiff"] = ("Показать различия", "Show differences"),
        ["tools.diffEmpty"] = ("Различий между версиями нет", "No differences between versions"),
        ["tools.prototypes"] = ("Прототипы", "Prototypes"),
        ["tools.prototypesSearch"] = ("Поиск в прототипах (id, тип, поле)…", "Search prototypes (id, type, field)…"),
        ["tools.prototypesSearchBtn"] = ("Искать", "Search"),
        ["tools.prototypesNone"] = ("Ничего не найдено", "Nothing found"),
        ["tools.lint"] = ("Моды", "Mods"),
        ["tools.lintRun"] = ("Проверка модов", "Mod lint"),
        ["tools.lintNoHooks"] = ("Нет модов для проверки", "No mods to check"),
        ["tools.lintNoAssemblies"] = ("В этой сборке нет DLL для проверки", "No DLLs in this build"),
        ["tools.playSound"] = ("Играть", "Play"),
        ["tools.stopSound"] = ("Стоп", "Stop"),
        ["tools.rsiScale"] = ("Масштаб", "Scale"),
        ["tools.folders"] = ("Папки", "Folders"),
        ["tools.list"] = ("Список", "List"),
        ["tools.loading"] = ("Загружаем содержимое…", "Loading content…"),
    };

    public static string Current { get; private set; } = Russian;

    public static event Action? Changed;

    public static string T(string key) =>
        Strings.TryGetValue(key, out var pair) ? (Current == English ? pair.En : pair.Ru) : key;

    public static void SetLanguage(string code)
    {
        var normalized = string.Equals(code, English, StringComparison.OrdinalIgnoreCase) ? English : Russian;
        var changed = normalized != Current;
        Current = normalized;
        ApplyToResources();
        if (changed) Changed?.Invoke();
    }

    public static void ApplyToResources()
    {
        if (Application.Current is not { } app) return;
        foreach (var (key, pair) in Strings)
            app.Resources[key] = Current == English ? pair.En : pair.Ru;
    }
}
