namespace AssetSalad.App.Services;

public enum AppLanguage
{
    English,
    Russian,
    Spanish
}

public static class Localization
{
    private static readonly string ConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AssetSalad",
        "language.txt");

    private static AppLanguage _current = LoadSavedLanguage();

    public static AppLanguage Current => _current;

    public static event EventHandler? LanguageChanged;

    public static void SetLanguage(AppLanguage language)
    {
        if (_current == language)
            return;

        _current = language;
        SaveLanguage(language);
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static string T(string key)
    {
        if (Strings.TryGetValue(key, out var entry))
        {
            return _current switch
            {
                AppLanguage.Russian => entry.Ru,
                AppLanguage.Spanish => entry.Es,
                _ => entry.En
            };
        }
        return key;
    }

    private static AppLanguage LoadSavedLanguage()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string raw = File.ReadAllText(ConfigPath).Trim().ToLowerInvariant();
                return raw switch
                {
                    "ru" => AppLanguage.Russian,
                    "es" => AppLanguage.Spanish,
                    _ => AppLanguage.English
                };
            }
        }
        catch
        {
            // Default to English if config cannot be read
        }
        return AppLanguage.English;
    }

    private static void SaveLanguage(AppLanguage language)
    {
        try
        {
            string? dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string code = language switch
            {
                AppLanguage.Russian => "ru",
                AppLanguage.Spanish => "es",
                _ => "en"
            };
            File.WriteAllText(ConfigPath, code);
        }
        catch
        {
            // Ignore write errors
        }
    }

    private static readonly Dictionary<string, (string En, string Ru, string Es)> Strings = new(StringComparer.Ordinal)
    {
        // Menus
        ["menu_file"] = ("&File", "&Файл", "&Archivo"),
        ["menu_open"] = ("&Open...", "&Открыть...", "&Abrir..."),
        ["menu_save"] = ("&Save", "&Сохранить", "&Guardar"),
        ["menu_save_as"] = ("Save &As...", "Сохранить &как...", "Guardar &como..."),
        ["menu_revert_all"] = ("&Revert All Changes", "&Откатить все изменения", "&Revertir todos los cambios"),
        ["menu_export_all"] = ("&Export All Assets...", "&Экспортировать все ассеты...", "&Exportar todos los recursos..."),
        ["menu_auto_backup"] = ("Auto-&Backup (.bak) on Save", "Авто-&бэкап (.bak) при сохранении", "Copia &automática (.bak) al guardar"),
        ["menu_disable_warnings"] = ("Disable &Warnings (Not Recommended)", "Отключить &предупреждения (Не рекомендуется)", "Desactivar &advertencias (No recomendado)"),
        ["menu_load_tpk"] = ("Load &ClassData (.tpk)...", "Загрузить &ClassData (.tpk)...", "Cargar &ClassData (.tpk)..."),
        ["menu_close_tab"] = ("&Close Tab", "&Закрыть вкладку", "&Cerrar pestaña"),
        ["menu_exit"] = ("E&xit", "В&ыход", "&Salir"),

        ["menu_asset"] = ("&Asset", "&Ассет", "&Recurso"),
        ["menu_revert_asset"] = ("&Revert Asset", "&Откатить ассет", "&Revertir recurso"),
        ["menu_clone_asset"] = ("&Clone Asset", "&Клонировать ассет", "&Clonar recurso"),
        ["menu_export_json"] = ("Export &JSON...", "Экспорт &JSON...", "Exportar &JSON..."),
        ["menu_import_json"] = ("Import &JSON...", "Импорт &JSON...", "Importar &JSON..."),
        ["menu_export_raw"] = ("&Export Raw (.bin)...", "&Экспорт Raw (.bin)...", "&Exportar Raw (.bin)..."),
        ["menu_import_raw"] = ("&Import Raw (.bin)...", "&Импорт Raw (.bin)...", "&Importar Raw (.bin)..."),
        ["menu_mark_removed"] = ("&Mark Removed", "&Пометить удалённым", "&Marcar como eliminado"),

        ["menu_language"] = ("&Language", "&Язык", "&Idioma"),
        ["menu_help"] = ("&Help", "&Справка", "&Ayuda"),
        ["menu_about"] = ("&About AssetSalad", "&О программе AssetSalad", "&Acerca de AssetSalad"),

        // Toolbar
        ["tb_open"] = ("Open", "Открыть", "Abrir"),
        ["tb_save"] = ("Save", "Сохранить", "Guardar"),
        ["tb_revert"] = ("Revert", "Откатить", "Revertir"),
        ["tb_revert_tip"] = (
            "Revert all unsaved changes back to the last saved state",
            "Откатить все несохранённые изменения к последнему сохранению",
            "Revertir todos los cambios no guardados al último estado guardado"),
        ["tb_export_all"] = ("Export All", "Экспорт всего", "Exportar todo"),

        // Empty state
        ["empty_hint"] = (
            "Open or drop a Unity .assets file to start",
            "Откройте или перетащите Unity .assets файл",
            "Abre o arrastra un archivo Unity .assets para empezar"),
        ["empty_open_btn"] = ("Open .assets...", "Открыть .assets...", "Abrir .assets..."),

        // Workspace
        ["ws_select_asset"] = ("Select an asset from the list", "Выберите ассет из списка", "Selecciona un recurso de la lista"),
        ["ws_export"] = ("Export...", "Экспорт...", "Exportar..."),
        ["ws_revert"] = ("Revert", "Откатить", "Revertir"),
        ["ws_inspector"] = ("Inspector / Hex", "Инспектор / Hex", "Inspector / Hex"),
        ["ws_search"] = ("Search...", "Поиск...", "Buscar..."),
        ["col_name"] = ("Name", "Имя", "Nombre"),
        ["col_type"] = ("Type", "Тип", "Tipo"),
        ["col_size"] = ("Size", "Размер", "Tamaño"),

        // Tabs & inspector buttons
        ["tab_props"] = ("Properties", "Свойства", "Propiedades"),
        ["tab_hex"] = ("Raw Hex", "Raw Hex", "Raw Hex"),
        ["tab_script"] = ("C# Source", "Код C#", "Código C#"),
        ["btn_copy_cs"] = ("Copy C#", "Копировать C#", "Copiar C#"),
        ["btn_apply"] = ("Apply", "Применить", "Aplicar"),
        ["btn_add_item"] = ("+ Add Item", "+ Добавить", "+ Añadir"),
        ["btn_remove"] = ("- Remove", "- Удалить", "- Eliminar"),
        ["btn_jump_pptr"] = ("Jump to PPtr", "Перейти по PPtr", "Ir a PPtr"),
        ["btn_export_bin"] = ("Export .bin...", "Экспорт .bin...", "Exportar .bin..."),
        ["btn_import_bin"] = ("Import .bin...", "Импорт .bin...", "Importar .bin..."),
        ["btn_export_json"] = ("Export JSON...", "Экспорт JSON...", "Exportar JSON..."),
        ["btn_import_json"] = ("Import JSON...", "Импорт JSON...", "Importar JSON..."),
        ["btn_mark_removed"] = ("Mark Removed", "Пометить удалённым", "Marcar eliminado"),
        ["script_hint"] = (
            "Click 'C# Source' to decompile via ICSharpCode.Decompiler.",
            "Нажмите «Код C#», чтобы декомпилировать через ICSharpCode.Decompiler.",
            "Haz clic en 'Código C#' para descompilar con ICSharpCode.Decompiler."),

        // Dialogs
        ["dlg_backup_title"] = ("Create One-Time Backup?", "Создать разовый бэкап?", "¿Crear copia de seguridad única?"),
        ["dlg_backup_body"] = (
            "No backup exists yet for '{0}'.\n\nCreate a one-time backup (.bak) before saving?\n(If Yes, it will be created once and never touched again.)",
            "Для файла «{0}» ещё нет бэкапа.\n\nСоздать одноразовый бэкап (.bak) перед сохранением?\n(Если Да — он создастся один раз и больше не будет трогаться.)",
            "Aún no existe una copia de seguridad para '{0}'.\n\n¿Crear una copia única (.bak) antes de guardar?\n(Si eliges Sí, se creará una sola vez y no se sobrescribirá.)"),

        ["dlg_risky_title"] = ("Not Recommended — {0}", "Не рекомендуется — {0}", "No recomendado — {0}"),
        ["dlg_risky_body"] = (
            "AssetSalad does not recommend modifying or replacing '{0}' assets ({1} #{2}).\n\n{3}\n\nAre you sure you want to continue with '{4}'?",
            "AssetSalad не рекомендует изменять или заменять ассеты типа «{0}» ({1} #{2}).\n\n{3}\n\nВы уверены, что хотите продолжить действие «{4}»?",
            "AssetSalad no recomienda modificar ni reemplazar recursos '{0}' ({1} #{2}).\n\n{3}\n\n¿Seguro que quieres continuar con '{4}'?"),

        ["dlg_export_title"] = ("Exporting {0}...", "Экспорт {0}...", "Exportando {0}..."),
        ["dlg_export_prep"] = ("Preparing export...", "Подготовка экспорта...", "Preparando exportación..."),
        ["dlg_cancel"] = ("Cancel", "Отмена", "Cancelar"),
        ["dlg_stopping"] = ("Stopping...", "Остановка...", "Deteniendo..."),
        ["dlg_export_done"] = ("Export All Assets", "Экспорт всех ассетов", "Exportar todos los recursos"),
        ["dlg_export_cancelled"] = ("Export Cancelled", "Экспорт отменён", "Exportación cancelada"),

        ["dlg_remove_title"] = ("Confirm Remove Asset", "Подтверждение удаления", "Confirmar eliminación"),
        ["dlg_remove_body"] = (
            "Mark '{0}' (#{1}) as removed when saving?",
            "Пометить «{0}» (#{1}) как удалённый при сохранении?",
            "¿Marcar '{0}' (#{1}) como eliminado al guardar?"),
        ["dlg_ext_title"] = ("External Reference Not Found", "Внешняя ссылка не найдена", "Referencia externa no encontrada"),
        ["dlg_ext_body"] = (
            "External asset reference (m_FileID = {0}, m_PathID = {1}) could not be resolved in the same folder.",
            "Внешняя ссылка (m_FileID = {0}, m_PathID = {1}) не найдена в этой же папке.",
            "No se pudo resolver la referencia externa (m_FileID = {0}, m_PathID = {1}) en la misma carpeta."),
        ["dlg_export_json_err_title"] = ("Export JSON Error", "Ошибка экспорта JSON", "Error al exportar JSON"),
        ["dlg_export_json_err_body"] = (
            "Could not deserialize this asset into a JSON parameter tree (no TypeTree / schema available).",
            "Не удалось разобрать этот ассет в дерево JSON (нет TypeTree / схемы).",
            "No se pudo deserializar este recurso en un árbol JSON (sin TypeTree / esquema)."),
        ["dlg_clone_err_title"] = ("Clone Error", "Ошибка клонирования", "Error al clonar"),
        ["dlg_clone_err_body"] = ("Could not clone asset.", "Не удалось клонировать ассет.", "No se pudo clonar el recurso."),
        ["dlg_mesh_err_title"] = ("Export Mesh Error", "Ошибка экспорта меша", "Error al exportar malla"),
        ["dlg_mesh_err_body"] = ("Failed to export mesh.", "Не удалось экспортировать меш.", "Error al exportar la malla."),
        ["dlg_swap_tex_title"] = ("Swap Texture", "Замена текстуры", "Cambiar textura"),
        ["dlg_swap_tex_body"] = ("No Texture2D assets found in this file.", "В этом файле не найдено текстур Texture2D.", "No se encontraron recursos Texture2D en este archivo."),
        ["dlg_play_err_title"] = ("Playback Error", "Ошибка воспроизведения", "Error de reproducción"),
        ["dlg_play_err_body"] = ("Could not play audio:\n{0}", "Не удалось воспроизвести аудио:\n{0}", "No se pudo reproducir el audio:\n{0}"),
        ["dlg_video_err_title"] = ("Video Playback Error", "Ошибка воспроизведения видео", "Error de reproducción de vídeo"),
        ["dlg_video_err_body"] = ("Could not open video player:\n{0}", "Не удалось открыть видеоплеер:\n{0}", "No se pudo abrir el reproductor de vídeo:\n{0}")
    };
}
