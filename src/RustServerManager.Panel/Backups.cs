using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <param name="File">Імʼя файлу в теці копій сервера.</param>
/// <param name="Created">Час за Гринвічем.</param>
/// <param name="Reason">manual, schedule, wipe, update, restore або готовий текст.</param>
public record BackupInfo(string File, DateTime Created, long Size, string Reason)
{
    /// <summary>Файл не читається або це не копія панелі.</summary>
    public bool Broken { get; init; }
    public int WorldSize { get; init; }
    public int Seed { get; init; }
    public string LevelUrl { get; init; } = "";
    /// <summary>uMod, з яким зробили копію. Самого uMod у копії немає.</summary>
    public string? OxideVersion { get; init; }
}

/// <summary>Резервні копії: zip-файли в backups/[сервер] поруч із рештою даних панелі.</summary>
public partial class BackupService(ConfigStore store, ServerManager servers) : IDisposable
{
    const string ManifestName = "rsmpro-backup.json";
    const string World = "server/" + ServerInstance.Identity;
    /// <summary>Усе, що потрапляє в копію. Відновлення замінює кожен із цих шляхів цілком.</summary>
    static readonly string[] Items =
    [
        World, "oxide/plugins", "oxide/config", "oxide/data", "oxide/lang", "oxide/oxide.config.json",
        "HarmonyMods", "HarmonyMods-disabled", "HarmonyMods-sources.json", "HarmonyConfig", "HarmonyData"
    ];
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <param name="SaveCreated">Гра вважає датою вайпу час створення файлу .sav, а zip його не зберігає.</param>
    record Manifest(DateTime Created, string Reason, ServerSettings Settings, string? OxideVersion, Dictionary<string, DateTime> SaveCreated);
    record Swap(List<SwapItem> Items, ServerSettings Settings);
    record SwapItem(string Path, bool Had);

    /// <summary>Робота, яку зараз видно на сторінці.</summary>
    public sealed class Job(string kind)
    {
        public string Kind => kind;
        public string Text { get; set; } = "";
        public int Percent { get; set; }
    }

    readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
    readonly ConcurrentDictionary<string, Job> _jobs = new();
    readonly ConcurrentDictionary<string, string> _errors = new();
    readonly ConcurrentDictionary<string, (long Size, DateTime Changed, BackupInfo Info)> _known = new();
    readonly CancellationTokenSource _closing = new();

    /// <summary>Для підробок у тестах, які перевизначають CreateAsync.</summary>
    protected BackupService() : this(null!, null!) { }

    string Folder(string id) => Path.Combine(store.Root, "backups", id);

    // ---- Створення ----

    /// <summary>
    /// Робить копію. Працює і на запущеному, і на зупиненому сервері, зокрема всередині WhileStoppedAsync.
    /// Якщо копію цього сервера вже роблять, чекає на її завершення.
    /// </summary>
    public virtual Task<BackupInfo> CreateAsync(ServerInstance server, string reason, CancellationToken ct) =>
        Locked(server, new Job("create"), job => CreateCore(server, reason, job, ct), ct);

    /// <summary>Копія за розкладом. Зайві старі копії за розкладом видаляє, решту не чіпає.</summary>
    public async Task ScheduledAsync(ServerInstance server, CancellationToken ct)
    {
        RequireIdle(server);
        await CreateAsync(server, "schedule", ct);
        foreach (var old in List(server.Config.Id).Where(b => b is { Reason: "schedule", Broken: false }).Skip(Keep(server.Config.Id)))
            TryDelete(Path.Combine(Folder(server.Config.Id), old.File)); // якщо файл саме завантажують, видалимо наступного разу
    }

    async Task<T> Locked<T>(ServerInstance server, Job job, Func<Job, Task<T>> work, CancellationToken ct)
    {
        var id = server.Config.Id;
        var gate = _gates.GetOrAdd(id, _ => new(1, 1));
        await gate.WaitAsync(ct);
        _jobs[id] = job;
        try { return await Task.Run(() => work(job), ct); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            throw new PanelException(Explain(e));
        }
        finally
        {
            _jobs.TryRemove(KeyValuePair.Create(id, job));
            gate.Release();
        }
    }

    static string Explain(Exception e) => e switch
    {
        InvalidDataException or JsonException => "Файл копії пошкоджено.",
        IOException { HResult: unchecked((int)0x80070070) } => "На диску скінчилося місце.",
        _ => $"Не вдалося прочитати або записати файл. {e.Message}"
    };

    async Task<BackupInfo> CreateCore(ServerInstance server, string reason, Job job, CancellationToken ct)
    {
        if (server.State == ServerState.Running)
        {
            job.Text = "Збереження світу";
            await SaveWorldAsync(server, ct);
        }
        job.Text = "Копіювання файлів";
        var files = Files(server.Dir);
        if (files.Count == 0) throw new PanelException("На сервері ще немає даних для копії.");
        var total = files.Sum(f => f.Length);
        var folder = Folder(server.Config.Id);
        Directory.CreateDirectory(folder);
        foreach (var left in Directory.GetFiles(folder, "*.tmp*")) File.Delete(left); // панель закрили посеред роботи
        RequireSpace(folder, total + files.Max(f => f.Length));

        var created = DateTime.UtcNow;
        string name;
        for (var i = 0; ; i++)
            if (!File.Exists(Path.Combine(folder, name = $"{created.ToLocalTime():yyyy-MM-dd_HH-mm-ss}{(i == 0 ? "" : $"-{i}")}.zip"))) break;
        var path = Path.Combine(folder, name);
        var temp = path + ".tmp";
        var part = path + ".tmp-part";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew))
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    var manifest = new Manifest(created, reason, server.Config.Settings, server.Config.OxideVersion,
                        files.Where(f => IsSave(f.Name)).ToDictionary(f => Relative(server.Dir, f), f => f.CreationTimeUtc));
                    using (var entry = zip.CreateEntry(ManifestName).Open()) JsonSerializer.Serialize(entry, manifest, Json);
                    long done = 0;
                    foreach (var file in files)
                    {
                        // Спершу швидкий знімок поруч: стискати файл, який гра ось-ось перепише, задовго.
                        foreach (var suffix in await SnapshotAsync(file.FullName, part, ct))
                        {
                            var entry = zip.CreateEntry(Relative(server.Dir, file) + suffix, CompressionLevel.Fastest);
                            if (file.LastWriteTime.Year is >= 1980 and <= 2107) entry.LastWriteTime = file.LastWriteTime;
                            await using var from = File.OpenRead(part + suffix);
                            await using var to = entry.Open();
                            await PumpAsync(from, to, job, done, total, ct);
                        }
                        done += file.Length;
                    }
                }
                stream.Flush(true);
            }
            File.Move(temp, path);
        }
        finally { foreach (var f in Directory.GetFiles(folder, name + ".tmp*")) TryDelete(f); }
        server.Log.Add("panel", "Резервну копію створено.");
        return Read(new FileInfo(path));
    }

    /// <summary>Зберігає світ і чекає, доки гра запише файл.</summary>
    static async Task SaveWorldAsync(ServerInstance server, CancellationToken ct)
    {
        var world = Path.Combine(server.Dir, World);
        var start = DateTime.UtcNow;
        try
        {
            // Якщо саме йде автозбереження, гра мовчки пропускає server.save. Тому дивимося на сам файл.
            for (var i = 0; i < 15; i++)
            {
                await server.QueryAsync("server.save", TimeSpan.FromMinutes(2));
                if (Directory.Exists(world) && new DirectoryInfo(world).EnumerateFiles("*.sav").Any(f => IsSave(f.Name) && f.LastWriteTimeUtc >= start)) return;
                await Task.Delay(1000, ct);
            }
        }
        catch (PanelException) { /* сервер зупиняється або завис: на диску лишається останнє збереження */ }
        server.Log.Add("error", "Сервер не підтвердив збереження світу. У копії буде останнє автозбереження.");
    }

    static bool IsSave(string name) => name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase);
    static string Relative(string dir, FileInfo file) => Path.GetRelativePath(dir, file.FullName).Replace('\\', '/');

    /// <summary>Файли для копії. Світ першим, щоб він був якомога ближчим до щойно зробленого збереження.</summary>
    static List<FileInfo> Files(string dir)
    {
        var all = new List<FileInfo>();
        foreach (var item in Items)
        {
            var path = Path.Combine(dir, item);
            if (File.Exists(path)) all.Add(new FileInfo(path));
            else if (Directory.Exists(path))
                all.AddRange(new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
        }
        var names = all.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var world = Path.GetFullPath(Path.Combine(dir, World)) + Path.DirectorySeparatorChar;
        return all.Where(f => !(f.FullName.StartsWith(world, StringComparison.OrdinalIgnoreCase) && Junk().IsMatch(f.FullName[world.Length..])))
            // Журнал бази копіюється разом із самою базою.
            .Where(f => !(Journal().Match(f.FullName) is { Success: true } m && names.Contains(f.FullName[..m.Index])))
            .OrderByDescending(f => IsSave(f.Name)).ToList();
    }

    /// <summary>
    /// Робить нерухомий знімок файлу й повертає суфікси створених частин ("" та, для бази, "-wal" чи "-journal").
    /// Порожньо: файл зник, доки до нього дійшла черга.
    /// </summary>
    public static async Task<string[]> SnapshotAsync(string file, string to, CancellationToken ct)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                var database = IsDatabase(file);
                var before = Stamp(file, database);
                var parts = new List<string>();
                foreach (var suffix in new[] { "-wal", "-journal" }) File.Delete(to + suffix); // від попередньої спроби: чужий журнал псує базу
                // База перед журналом: сторінки, які гра встигне перенести в базу під час копіювання, є і в журналі.
                foreach (var suffix in database ? new[] { "", "-wal", "-journal" } : [""])
                {
                    if (suffix != "" && !File.Exists(file + suffix)) continue;
                    await CopyAsync(file + suffix, to + suffix, database && suffix == "", ct);
                    parts.Add(suffix);
                }
                if (Stamp(file, database) == before || (i >= 9 && !database && !IsSave(file))) return [.. parts];
                if (i >= 9) throw new PanelException($"Гра постійно змінює файл {Path.GetFileName(file)}. Спробуйте ще раз.");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException && !File.Exists(file)) { return []; }
            catch (IOException) when (i < 9) { /* файл зайнятий, або журнал щойно зник */ }
            await Task.Delay(300, ct);
        }
    }

    static FileStream OpenShared(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0);

    static bool IsDatabase(string file) => Head(file, 0, 16).AsSpan().SequenceEqual("SQLite format 3\0"u8);

    /// <summary>
    /// Змінюється, якщо копію треба повторити. Гра тримає бази в режимі WAL: доки заголовок журналу той самий,
    /// журнал лише доповнюється, і база разом із ним завжди цілісна.
    /// </summary>
    static string Stamp(string file, bool database)
    {
        if (!database) return $"{new FileInfo(file).Length} {File.GetLastWriteTimeUtc(file).Ticks}";
        var wal = File.Exists(file + "-wal") ? Head(file + "-wal", 0, 32) : [];
        if (wal.Length > 0) return Convert.ToHexString(wal);
        var journal = File.Exists(file + "-journal") ? Head(file + "-journal", 0, 28) : [];
        return $"{Convert.ToHexString(Head(file, 24, 4))} {Convert.ToHexString(journal)}"; // 24: лічильник змін бази
    }

    static byte[] Head(string file, int offset, int count)
    {
        using var f = OpenShared(file);
        f.Position = offset;
        var bytes = new byte[count];
        return bytes[..f.ReadAtLeast(bytes, count, false)];
    }

    /// <summary>Тут SQLite тримає замок, і Windows не дає прочитати ці 512 байтів. Даних у них немає ніколи.</summary>
    const long LockAt = 1L << 30, LockSize = 512;

    static async Task CopyAsync(string from, string to, bool database, CancellationToken ct)
    {
        await using var source = OpenShared(from);
        await using var target = new FileStream(to, FileMode.Create);
        var buffer = new byte[1 << 20];
        while (true)
        {
            if (database && source.Position == LockAt && source.Length > LockAt)
            {
                target.Write(new byte[LockSize]);
                source.Position += LockSize;
            }
            var limit = database && source.Position < LockAt ? Math.Min(buffer.Length, LockAt - source.Position) : buffer.Length;
            var n = await source.ReadAsync(buffer.AsMemory(0, (int)limit), ct);
            if (n == 0) return;
            await target.WriteAsync(buffer.AsMemory(0, n), ct);
        }
    }

    static async Task PumpAsync(Stream from, Stream to, Job job, long done, long total, CancellationToken ct)
    {
        var buffer = new byte[1 << 20];
        for (int n; (n = await from.ReadAsync(buffer, ct)) > 0;)
        {
            await to.WriteAsync(buffer.AsMemory(0, n), ct);
            job.Percent = (int)Math.Min(100, 100 * (done += n) / Math.Max(1, total));
        }
    }

    static void RequireSpace(string folder, long bytes)
    {
        long free;
        try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return; } // мережева тека
        var missing = bytes + (512L << 20) - free; // запас, щоб не зупинити сам сервер
        if (missing > 0) throw new PanelException($"Замало місця на диску. Звільніть ще {missing / (double)(1 << 30):0.0} ГБ.");
    }

    // ---- Список ----

    /// <summary>Найновіші першими.</summary>
    public List<BackupInfo> List(string id)
    {
        var folder = new DirectoryInfo(Folder(id));
        return folder.Exists ? folder.GetFiles("*.zip").Where(f => FileName().IsMatch(f.Name)).Select(Read).OrderByDescending(b => b.Created).ToList() : [];
    }

    BackupInfo Read(FileInfo file)
    {
        // Сторінка питає список щосекунди, тож кожен архів відкриваємо один раз.
        if (_known.TryGetValue(file.FullName, out var k) && k.Size == file.Length && k.Changed == file.LastWriteTimeUtc) return k.Info;
        BackupInfo info;
        try
        {
            using var zip = ZipFile.OpenRead(file.FullName);
            var m = ReadManifest(zip);
            info = new(file.Name, m.Created, file.Length, m.Reason)
            { WorldSize = m.Settings.WorldSize, Seed = m.Settings.Seed, LevelUrl = m.Settings.LevelUrl, OxideVersion = m.OxideVersion };
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
        {
            info = new(file.Name, file.LastWriteTimeUtc, file.Length, "") { Broken = true };
            if (e is not InvalidDataException and not JsonException) return info; // файл тимчасово зайнятий
        }
        _known[file.FullName] = (file.Length, file.LastWriteTimeUtc, info);
        return info;
    }

    static Manifest ReadManifest(ZipArchive zip)
    {
        using var stream = (zip.GetEntry(ManifestName) ?? throw new InvalidDataException()).Open();
        var m = JsonSerializer.Deserialize<Manifest>(stream);
        return m is { Settings: { Level: not null, LevelUrl: not null }, SaveCreated: not null, Reason: not null } ? m : throw new InvalidDataException();
    }

    public string PathOf(string id, string file)
    {
        var path = Path.Combine(Folder(id), FileName().IsMatch(file) ? file : "?");
        return FileName().IsMatch(file) && File.Exists(path) ? path : throw new PanelException("Такої копії вже немає. Оновіть сторінку.");
    }

    public void Delete(string id, string file)
    {
        var path = PathOf(id, file);
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PanelException("Копія зараз використовується. Спробуйте трохи пізніше."); }
        _known.TryRemove(path, out _);
    }

    string KeepPath(string id) => Path.Combine(Folder(id), "keep.txt");
    public int Keep(string id) => File.Exists(KeepPath(id)) && int.TryParse(File.ReadAllText(KeepPath(id)), out var n) && n > 0 ? n : 7;
    public void SetKeep(string id, int count)
    {
        if (count is < 1 or > 365) throw new PanelException("Кількість копій має бути від 1 до 365.");
        Directory.CreateDirectory(Folder(id));
        File.WriteAllText(KeepPath(id), $"{count}");
    }

    public object View(string id) => new { items = List(id), keep = Keep(id), job = _jobs.GetValueOrDefault(id), error = _errors.GetValueOrDefault(id) };

    // ---- Робота з кнопок сторінки ----

    static void RequireIdle(ServerInstance server)
    {
        if (server.State is ServerState.Installing or ServerState.Stopping) throw new PanelException("Зачекайте, доки завершиться поточна дія.");
    }

    public Task StartCreate(ServerInstance server)
    {
        RequireIdle(server);
        return Run(server, new Job("create"), "Копію не створено", job => Locked(server, job, _ => CreateCore(server, "manual", job, _closing.Token), _closing.Token));
    }

    /// <param name="restart">Дозвіл зупинити сервер, який працює. Після відновлення він запуститься знову.</param>
    public Task StartRestore(ServerInstance server, string file, bool restart)
    {
        var path = PathOf(server.Config.Id, file);
        RequireIdle(server);
        if (!restart && server.State is ServerState.Running or ServerState.Starting) throw new PanelException("Спершу зупиніть сервер.");
        return Run(server, new Job("restore"), "Відновлення не вдалося", job => RestoreAsync(server, path, job));
    }

    /// <summary>Довга робота у фоні: сторінку можна закрити. Помилку покаже View.</summary>
    Task Run(ServerInstance server, Job job, string failure, Func<Job, Task> work)
    {
        var id = server.Config.Id;
        if (!_jobs.TryAdd(id, job)) throw new PanelException("Зачекайте, доки завершиться робота з копією цього сервера.");
        _errors.TryRemove(id, out _);
        return Task.Run(async () =>
        {
            try { await work(job); }
            catch (OperationCanceledException) { _errors[id] = $"{failure}: роботу скасовано."; }
            catch (Exception e)
            {
                _errors[id] = $"{failure}: {e.Message}";
                if (job.Kind == "create") server.Log.Add("error", _errors[id]); // про відновлення вже написав WhileStoppedAsync
                server.Raise("failed", _errors[id]);
            }
            finally { _jobs.TryRemove(KeyValuePair.Create(id, job)); }
        });
    }

    // ---- Відновлення ----

    static string Staging(ServerInstance server) => Path.Combine(server.Dir, ".rsmpro-restore");
    static string SwapPath(ServerInstance server) => Path.Combine(Staging(server), "swap.json");

    async Task RestoreAsync(ServerInstance server, string path, Job job)
    {
        var live = server.State is ServerState.Running or ServerState.Starting;
        if (live)
        {
            job.Text = "Зупинка сервера";
            await server.StopAsync();
        }
        try
        {
            await server.WhileStoppedAsync("Відновлення з копії", ct => Locked(server, job, async _ => { await RestoreCore(server, path, job, ct); return true; }, ct));
        }
        finally
        {
            // Після невдачі дані такі, як були, тож сервер, який працював, має працювати далі.
            if (live && server.State == ServerState.Stopped && !File.Exists(SwapPath(server))) server.Start();
        }
    }

    async Task RestoreCore(ServerInstance server, string path, Job job, CancellationToken ct)
    {
        Recover(server);
        using var zip = ZipFile.OpenRead(path);
        var manifest = ReadManifest(zip);
        var fresh = Path.Combine(Staging(server), "new");
        var entries = zip.Entries.Where(e => e.FullName != ManifestName && !e.FullName.EndsWith('/')).Select(e => (Entry: e, Target: Target(fresh, e.FullName))).ToList();
        var total = entries.Sum(e => e.Entry.Length);
        RequireSpace(server.Dir, total);

        if (Files(server.Dir).Count > 0) await CreateCore(server, "restore", job, ct);
        Step("Розпакування копії");
        try
        {
            long done = 0;
            foreach (var (entry, target) in entries)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using (var from = entry.Open())
                await using (var to = new FileStream(target, FileMode.CreateNew)) await PumpAsync(from, to, job, done, total, ct);
                File.SetLastWriteTime(target, entry.LastWriteTime.DateTime);
                if (manifest.SaveCreated.TryGetValue(entry.FullName, out var born)) File.SetCreationTimeUtc(target, born);
                done += entry.Length;
            }
        }
        catch { TryDeleteFolder(Staging(server)); throw; }

        ct.ThrowIfCancellationRequested();
        Step("Заміна файлів");
        Replace(server, manifest.Settings);
        server.Log.Add("panel", "Сервер відновлено з копії.");
        if (manifest.OxideVersion is not null && server.Config.OxideVersion is null)
            server.Log.Add("error", "У копії є плагіни, а uMod на сервері немає. Встановіть його на вкладці «Моди».");

        void Step(string text) { (job.Text, job.Percent) = (text, 0); server.SetActivity(text); }
    }

    /// <summary>Перевіряє шлях з архіву: він міг потрапити в теку копій звідки завгодно.</summary>
    static string Target(string root, string name)
    {
        var target = Path.GetFullPath(Path.Combine(root, name));
        var ok = !name.Contains('\\') && !name.Contains(':')
            && name.Split('/').All(p => p != "" && !p.EndsWith('.') && !p.EndsWith(' '))
            && Items.Any(i => name.StartsWith(i + "/", StringComparison.OrdinalIgnoreCase) || (i.EndsWith(".json") && name == i))
            && target.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        return ok ? target : throw new PanelException("У копії є файли, яких там не має бути. Відновлення скасовано.");
    }

    void Replace(ServerInstance server, ServerSettings from)
    {
        var (fresh, old) = (Path.Combine(Staging(server), "new"), Path.Combine(Staging(server), "old"));
        var items = Items.Select(i => new SwapItem(i, Path.Exists(Path.Combine(server.Dir, i))))
            .Where(i => i.Had || Path.Exists(Path.Combine(fresh, i.Path))).ToList();
        // Якщо ПК вимкнеться посеред заміни, панель за цим файлом поверне все як було.
        WriteDurably(SwapPath(server), JsonSerializer.Serialize(new Swap(items, server.Config.Settings)));
        try
        {
            SetWorld(server, from);
            foreach (var (path, had) in items)
            {
                if (had) Move(Path.Combine(server.Dir, path), Path.Combine(old, path));
                if (Path.Exists(Path.Combine(fresh, path))) Move(Path.Combine(fresh, path), Path.Combine(server.Dir, path));
            }
            File.Delete(SwapPath(server)); // відтепер відновлення відбулося
        }
        catch { Recover(server); throw; }
        TryDeleteFolder(Staging(server));
    }

    void SetWorld(ServerInstance server, ServerSettings from) => servers.Update(server.Config.Id,
        server.Config.Settings with { Level = from.Level, Seed = from.Seed, WorldSize = from.WorldSize, LevelUrl = from.LevelUrl });

    /// <summary>Скасовує незавершену заміну файлів. Викликається після помилки і під час запуску панелі.</summary>
    public void Recover(ServerInstance server)
    {
        if (server.State is not (ServerState.Stopped or ServerState.NotInstalled or ServerState.Installing) || !Directory.Exists(Staging(server))) return;
        if (File.Exists(SwapPath(server)))
        {
            var swap = JsonSerializer.Deserialize<Swap>(File.ReadAllText(SwapPath(server)))!;
            foreach (var (path, had) in swap.Items.AsEnumerable().Reverse())
            {
                var (current, old) = (Path.Combine(server.Dir, path), Path.Combine(Staging(server), "old", path));
                if (had && !Path.Exists(old)) continue; // до цього шляху заміна не дійшла
                // Не видаляємо, а відсуваємо: видалення може зупинитися на півдорозі.
                if (Path.Exists(current)) Move(current, Path.Combine(Staging(server), "undone", path));
                if (had) Move(old, current);
            }
            SetWorld(server, swap.Settings);
            File.Delete(SwapPath(server));
            server.Log.Add("panel", "Відновлення не завершилося. Файли сервера повернуто до попереднього стану.");
        }
        TryDeleteFolder(Staging(server));
    }

    /// <summary>Перейменовує файл або теку. Антивірус чи Провідник можуть на мить тримати їх відкритими.</summary>
    static void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        for (var i = 0; ; i++)
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(250); }
    }

    static void WriteDurably(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var f = new FileStream(path + ".tmp", FileMode.Create)) { f.Write(System.Text.Encoding.UTF8.GetBytes(text)); f.Flush(true); }
        File.Move(path + ".tmp", path, true);
    }

    static void TryDelete(string file) { try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    static void TryDeleteFolder(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* приберемо наступного разу */ }
    }

    public void Dispose() { _closing.Cancel(); GC.SuppressFinalize(this); }

    [GeneratedRegex(@"^[A-Za-z0-9_\-]{1,100}\.zip\z")] private static partial Regex FileName();
    [GeneratedRegex(@"-(wal|shm|journal)\z", RegexOptions.IgnoreCase)] private static partial Regex Journal();
    /// <summary>Журнали, старі збереження й те, що гра під час запуску створює з карти сама (.navmesh, _occlusion).</summary>
    [GeneratedRegex(@"^command_history\\|\.sav\.[^\\]*\z|\.navmesh[^\\]*\z|_occlusion_\d+\.dat\z|\.log\z|^Log\.[^\\]*\z", RegexOptions.IgnoreCase)] private static partial Regex Junk();
}

/// <summary>Резервні копії світу, налаштувань, плагінів і модів.</summary>
public static class BackupsFeature
{
    record KeepBody(int Keep);
    record RestoreBody(bool Restart);

    public static IServiceCollection AddBackups(this IServiceCollection services) => services.AddSingleton<BackupService>();

    public static RouteGroupBuilder MapBackups(this RouteGroupBuilder api)
    {
        var services = ((IEndpointRouteBuilder)api).ServiceProvider;
        var (backups, servers) = (services.GetRequiredService<BackupService>(), services.GetRequiredService<ServerManager>());
        foreach (var server in servers.All)
            try { backups.Recover(server); }
            catch (Exception e) { server.Log.Add("error", $"Не вдалося завершити відновлення з копії. {e.Message}"); }
        services.GetRequiredService<Scheduler>().Handle("backup", (server, _, ct) => backups.ScheduledAsync(server, ct));

        api.MapGet("/servers/{id}/backups", (string id) => { servers.Get(id); return backups.View(id); });
        api.MapPost("/servers/{id}/backups", (string id) => { _ = backups.StartCreate(servers.Get(id)); });
        api.MapPut("/servers/{id}/backups/keep", (string id, KeepBody b) => { servers.Get(id); backups.SetKeep(id, b.Keep); });
        api.MapGet("/servers/{id}/backups/{file}", (string id, string file) =>
        {
            servers.Get(id);
            return Results.File(backups.PathOf(id, file), "application/zip", file, enableRangeProcessing: true);
        });
        api.MapDelete("/servers/{id}/backups/{file}", (string id, string file) => { servers.Get(id); backups.Delete(id, file); });
        api.MapPost("/servers/{id}/backups/{file}/restore", (string id, string file, RestoreBody b) => { _ = backups.StartRestore(servers.Get(id), file, b.Restart); });
        return api;
    }
}
