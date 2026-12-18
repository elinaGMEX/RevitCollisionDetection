using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

[assembly: AssemblyCompany("GMEX")]
[assembly: AssemblyCopyright("GMEX")]

namespace SectionCheck.Updates
{
    public sealed class DocumentState
    {
        public bool Linked,
            Modifiable,
            ReadOnly;
    }

    public static class UpdateSafety
    {
        public static bool CanSwitch(IEnumerable<DocumentState> documents)
        {
            return !documents.Any(d => d.Modifiable || !d.Linked && d.ReadOnly);
        }
    }

    public sealed class UpdateManifest
    {
        public string Id,
            Version,
            Channel,
            RuntimeFile,
            Sha256,
            Changes,
            CreatedUtc,
            LoaderSha256,
            AssistantSha256,
            Signature,
            SourceFingerprint;
        public int LoaderApi = 1;
        public bool RequiresRestart;
    }

    public static class UpdateTrust
    {
        public const string PublicKeyXml =
            "<RSAKeyValue><Modulus>uaxG8AFsRkpyVTycEamdl/GHT2rwWN69RtrY/lcbyeir7dHmxfNwGcDUF3I/dwTiRTfPhaM+f6xdMqPEmg1PEpVR2GgTHQp9/PlzW3EX4SYl+ImVnlGMrXQQiHkSAfLJ4YH4TZ231eLfKIPI2t+yijkLoa3hghM9lbZfjIbhuizMWatxSO1PeNr2CTz3IFCiOgIitWB+Rqv1wtKB1rFyduSHfGRzWQygDX8HpjYBJ7dds8tyAUOJuKiD9lF7DrbZ/AoBvNYV4Aoo8jjA2eZBZ+7jL3ozCou/bB/qfZ6JyvTsfbITpzR7rgbzb77VaKktKyyUgU8w7280iF/uH8amCHSXK4uhAfMeDFctPJeE6ZeF9LGxHLcsBbbHwRRYQvmsZ6lhgKQbuCtlaaWjOvjlhrf2u2vYR1o9uXa/F+MlCqdaTynpqtFkhQ+SPxVk3Di7GUNsbo0nwWWW6S+mI0m8kSvlOzmwqven2LUGq6v0LvxvdUc1AiywLSx70+bHHRVV</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
#if UPDATE_TESTS
        public static string TestPublicKey;
#endif

        public static byte[] Payload(UpdateManifest m)
        {
            return Encoding.UTF8.GetBytes(
                String.Join(
                    "\n",
                    new string[]
                    {
                        "1",
                        m.Id,
                        m.Version,
                        m.Channel,
                        m.RuntimeFile,
                        m.Sha256,
                        m.Changes,
                        m.CreatedUtc,
                        m.LoaderSha256,
                        m.AssistantSha256,
                        m.LoaderApi.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        m.RequiresRestart ? "true" : "false",
                        m.SourceFingerprint,
                    }.Select(v =>
                        v == null ? "~" : Convert.ToBase64String(Encoding.UTF8.GetBytes(v))
                    )
                )
            );
        }

        public static void Verify(UpdateManifest m, bool required)
        {
            if (String.IsNullOrEmpty(m.Signature))
            {
                if (required)
                    throw new InvalidDataException(
                        "Автоматическое обновление требует подписи издателя."
                    );
                return;
            }
            try
            {
                using (var rsa = new RSACryptoServiceProvider())
                {
                    string key = PublicKeyXml;
#if UPDATE_TESTS
                    if (TestPublicKey != null)
                        key = TestPublicKey;
#endif
                    rsa.FromXmlString(key);
                    if (
                        !rsa.VerifyData(
                            Payload(m),
                            CryptoConfig.MapNameToOID("SHA256"),
                            Convert.FromBase64String(m.Signature)
                        )
                    )
                        throw new InvalidDataException("Подпись обновления не подтверждена.");
                }
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException("Повреждена подпись обновления.", ex);
            }
        }
    }

    public sealed class UpdateState
    {
        public string Current,
            Previous,
            Channel = "RELEASE",
            Feed;
        public bool AutoDev;

        [ScriptIgnore]
        public string LoadedFingerprint;
        public List<string> History = new List<string>();
    }

    public static class UpdateJson
    {
        public static string Write(object value)
        {
            return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Serialize(value);
        }

        public static T Read<T>(string path)
        {
            return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Deserialize<T>(
                File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF')
            );
        }

        public static void Atomic(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, Write(value), new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(temporary, path, path + ".backup", true);
            else
                File.Move(temporary, path);
        }

        public static string Hash(string path)
        {
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
        }

        public static string HashBytes(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }
    }

    public sealed class UpdateStore
    {
        public readonly string Root;
        public string StatePath
        {
            get { return Path.Combine(Root, "active.json"); }
        }

        public UpdateStore(string root)
        {
            Root = Path.GetFullPath(root);
            Directory.CreateDirectory(Root);
        }

        public static void Validate(UpdateManifest m)
        {
            Version version;
            if (
                m == null
                || !Regex.IsMatch(m.Id ?? "", @"^[A-Za-z0-9][A-Za-z0-9._-]{0,100}$")
                || !System.Version.TryParse(m.Version, out version)
                || m.Channel != "DEV" && m.Channel != "RELEASE"
                || m.RuntimeFile != "SectionCheck.Runtime." + m.Id + ".dll"
                || !Regex.IsMatch(m.Sha256 ?? "", @"^[a-fA-F0-9]{64}$")
                || m.LoaderApi < 1
                || !String.IsNullOrEmpty(m.LoaderSha256)
                    && !Regex.IsMatch(m.LoaderSha256, @"^[a-fA-F0-9]{64}$")
            )
                throw new InvalidDataException("Некорректный комплект обновления.");
        }

        public string Folder(string id)
        {
            if (!Regex.IsMatch(id ?? "", @"^[A-Za-z0-9][A-Za-z0-9._-]{0,100}$"))
                throw new InvalidDataException("Некорректный идентификатор версии.");
            return Path.Combine(Root, "Versions", id);
        }

        static UpdateState Parse(byte[] bytes)
        {
            var state = new JavaScriptSerializer().Deserialize<UpdateState>(
                Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')
            );
            if (
                state == null
                || state.History == null
                || state.Channel != "DEV" && state.Channel != "RELEASE"
            )
                throw new InvalidDataException("Повреждены настройки загрузчика.");
            return state;
        }

        public UpdateState Read()
        {
            if (!File.Exists(StatePath))
                return new UpdateState();
            var bytes = File.ReadAllBytes(StatePath);
            UpdateState state;
            try
            {
                state = Parse(bytes);
            }
            catch (Exception ex)
            {
                if (
                    !(ex is ArgumentException)
                        && !(ex is InvalidOperationException)
                        && !(ex is InvalidDataException)
                    || !File.Exists(StatePath + ".backup")
                )
                    throw;
                state = Parse(File.ReadAllBytes(StatePath + ".backup"));
                state.History.Add(
                    DateTime.UtcNow.ToString("o") + " Восстановлено резервное состояние загрузчика."
                );
            }
            state.LoadedFingerprint = UpdateJson.HashBytes(bytes);
            return state;
        }

        public void Save(UpdateState state)
        {
            using (
                var guard = new FileStream(
                    Path.Combine(Root, "state.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
            {
                string existing = File.Exists(StatePath) ? UpdateJson.Hash(StatePath) : null;
                if (existing != state.LoadedFingerprint)
                    throw new IOException(
                        "Состояние обновлений изменилось другим процессом. Повторите действие."
                    );
                string fingerprint = UpdateJson.HashBytes(
                    Encoding.UTF8.GetBytes(UpdateJson.Write(state))
                );
                UpdateJson.Atomic(StatePath, state);
                state.LoadedFingerprint = fingerprint;
            }
        }

        public UpdateManifest Get(string id)
        {
            string folder = Folder(id);
            var m = UpdateJson.Read<UpdateManifest>(Path.Combine(folder, "update.json"));
            Validate(m);
            UpdateTrust.Verify(m, false);
            if (
                m.Id != id
                || !String.Equals(
                    UpdateJson.Hash(Path.Combine(folder, m.RuntimeFile)),
                    m.Sha256,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                throw new InvalidDataException("Контрольная сумма версии не совпала.");
            return m;
        }

        public UpdateManifest Stage(string source)
        {
            source = Path.GetFullPath(source);
            var m = UpdateJson.Read<UpdateManifest>(Path.Combine(source, "update.json"));
            Validate(m);
            UpdateTrust.Verify(m, true);
            string file = Path.Combine(source, m.RuntimeFile);
            if (!String.Equals(UpdateJson.Hash(file), m.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Обновление повреждено: SHA-256 не совпадает.");
            string destination = Folder(m.Id);
            if (Directory.Exists(destination))
            {
                var existing = Get(m.Id);
                if (
                    existing.Sha256 != m.Sha256
                    || UpdateJson.Write(existing) != UpdateJson.Write(m)
                )
                    throw new InvalidDataException(
                        "Идентификатор уже принадлежит другому комплекту."
                    );
                return existing;
            }
            string temporary = destination + ".stage-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(temporary);
            File.Copy(file, Path.Combine(temporary, m.RuntimeFile));
            UpdateJson.Atomic(Path.Combine(temporary, "update.json"), m);
            if (!String.IsNullOrEmpty(m.LoaderSha256))
            {
                string loader = Path.Combine(source, "SectionCheck.Loader.dll");
                if (
                    !String.Equals(
                        UpdateJson.Hash(loader),
                        m.LoaderSha256,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                    throw new InvalidDataException("Контрольная сумма загрузчика не совпала.");
                File.Copy(loader, Path.Combine(temporary, "SectionCheck.Loader.dll"));
            }
            if (!String.IsNullOrEmpty(m.AssistantSha256))
            {
                string assistant = Path.Combine(source, "UpdateAssistant.exe");
                if (
                    !String.Equals(
                        UpdateJson.Hash(assistant),
                        m.AssistantSha256,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                    throw new InvalidDataException("Контрольная сумма помощника не совпала.");
                File.Copy(assistant, Path.Combine(temporary, "UpdateAssistant.exe"));
            }
            Directory.Move(temporary, destination);
            return Get(m.Id);
        }

        public List<UpdateManifest> Available(UpdateState state)
        {
            var result = new List<UpdateManifest>();
            string feed = state.Feed;
            if (String.IsNullOrWhiteSpace(feed) || !Directory.Exists(feed))
                return result;
            foreach (string directory in Directory.GetDirectories(feed))
            {
                string file = Path.Combine(directory, "update.json");
                if (!File.Exists(file))
                    continue;
                try
                {
                    var m = UpdateJson.Read<UpdateManifest>(file);
                    Validate(m);
                    UpdateTrust.Verify(m, state.AutoDev);
                    if (m.Channel == state.Channel && Path.GetFileName(directory) == m.Id)
                        result.Add(m);
                }
                catch (ArgumentException) { }
                catch (InvalidDataException) { }
            }
            return result
                .OrderByDescending(m => System.Version.Parse(m.Version))
                .ThenByDescending(m => m.CreatedUtc, StringComparer.Ordinal)
                .ThenByDescending(m => m.Id, StringComparer.Ordinal)
                .ToList();
        }
    }

    public sealed class RuntimeHandle
    {
        public readonly UpdateManifest Manifest;
        public readonly Assembly Assembly;
        readonly Type entry;

        public RuntimeHandle(UpdateManifest manifest, Assembly assembly)
        {
            Manifest = manifest;
            Assembly = assembly;
            if (
                assembly.GetName().Name != "SectionCheck.Runtime." + manifest.Id
                || assembly.GetName().Version.ToString() != manifest.Version
            )
                throw new InvalidDataException("Версия или имя DLL не соответствует манифесту.");
            entry = assembly.GetType("SectionCheck.RuntimeEntry", true);
            foreach (
                var rule in new[]
                {
                    Tuple.Create("Probe", typeof(string), 0),
                    Tuple.Create("Busy", typeof(bool), 0),
                    Tuple.Create("Stop", typeof(void), 0),
                    Tuple.Create("Configure", typeof(void), 1),
                    Tuple.Create("Open", typeof(void), 2),
                    Tuple.Create("Diagnostics", typeof(string), 0),
                }
            )
            {
                var method = entry.GetMethod(rule.Item1, BindingFlags.Public | BindingFlags.Static);
                if (
                    method == null
                    || method.ReturnType != rule.Item2
                    || method.GetParameters().Length != rule.Item3
                )
                    throw new InvalidDataException("Несовместимый контракт: " + rule.Item1);
            }
            if (
                entry.GetMethod("Configure").GetParameters()[0].ParameterType != typeof(Action)
                || entry.GetMethod("Open").GetParameters()[1].ParameterType != typeof(string)
                || entry.GetMethod("Open").GetParameters()[0].ParameterType != typeof(object)
                    && entry.GetMethod("Open").GetParameters()[0].ParameterType.FullName
                        != "Autodesk.Revit.UI.UIApplication"
            )
                throw new InvalidDataException("Несовместимые параметры контракта.");
            var probe = (string)Call("Probe");
            if (probe != manifest.Id)
                throw new InvalidDataException("Загружен код другой сборки: " + probe);
        }

        public object Call(string method, params object[] arguments)
        {
            try
            {
                return entry
                    .GetMethod(method, BindingFlags.Static | BindingFlags.Public)
                    .Invoke(null, arguments);
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException ?? ex;
            }
        }

        public bool Busy
        {
            get { return (bool)Call("Busy"); }
        }
    }

    public sealed class UpdateManager
    {
        public const int Api = 1,
            MaximumLoads = 8;
        public readonly UpdateStore Store;
        readonly Dictionary<string, RuntimeHandle> cache = new Dictionary<string, RuntimeHandle>(
            StringComparer.OrdinalIgnoreCase
        );
        int loads;
        public Action ConfigureCallback;
        public RuntimeHandle Current { get; private set; }
        public int LoadedCount
        {
            get { return loads; }
        }
        public string LastError { get; private set; }

        public UpdateManager(UpdateStore store)
        {
            Store = store;
        }

        RuntimeHandle Load(UpdateManifest m, bool starting = false)
        {
            RuntimeHandle known;
            if (cache.TryGetValue(m.Sha256, out known))
                return known;
            if (loads >= MaximumLoads)
                throw new InvalidOperationException(
                    "Достигнут лимит загрузок за сеанс. Требуется штатный перезапуск Revit."
                );
            if (m.LoaderApi != Api || m.RequiresRestart && !starting)
                throw new InvalidOperationException("Комплект требует обновления с перезапуском.");
            loads++;
            var handle = new RuntimeHandle(
                m,
                Assembly.Load(File.ReadAllBytes(Path.Combine(Store.Folder(m.Id), m.RuntimeFile)))
            );
            cache.Add(m.Sha256, handle);
            return handle;
        }

        public void Start()
        {
            var state = Store.Read();
            try
            {
                Current = Load(Store.Get(state.Current), true);
                Current.Call("Configure", ConfigureCallback);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                if (Current != null)
                    Current.Call("Stop");
                if (String.IsNullOrEmpty(state.Previous))
                    throw;
                Current = Load(Store.Get(state.Previous), true);
                Current.Call("Configure", ConfigureCallback);
                string failed = state.Current;
                state.Current = state.Previous;
                state.Previous = null;
                state.History.Add(
                    DateTime.UtcNow.ToString("o")
                        + " автоматический откат с "
                        + failed
                        + ": "
                        + ex.Message
                );
                Store.Save(state);
            }
        }

        public void Activate(string id, bool consent, Func<bool> safe)
        {
            if (safe == null || !safe() || Current != null && Current.Busy)
                throw new InvalidOperationException(
                    "Обновление отложено: завершите команды и транзакции."
                );
            var state = Store.Read();
            var m = Store.Get(id);
            UpdateTrust.Verify(m, !consent);
            if (m.Channel != state.Channel)
                throw new InvalidOperationException("Выберите канал этого обновления явно.");
            if (!consent && (m.Channel != "DEV" || !state.AutoDev))
                throw new InvalidOperationException("Требуется согласие на обновление.");
            if (Current != null && Current.Manifest.Id == id)
                return;
            using (
                var gate = new FileStream(
                    Path.Combine(Store.Root, "activation.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
            {
                var candidate = Load(m);
                if (!safe() || Current != null && Current.Busy)
                    throw new InvalidOperationException(
                        "Обновление отложено: состояние Revit изменилось."
                    );
                var previous = Current;
                try
                {
                    candidate.Call("Configure", ConfigureCallback);
                    if (previous != null)
                        previous.Call("Stop");
                    state = Store.Read();
                    state.Previous = previous == null ? state.Current : previous.Manifest.Id;
                    state.Current = m.Id;
                    state.History.Add(
                        DateTime.UtcNow.ToString("o") + " → " + m.Version + " / " + m.Id
                    );
                    if (state.History.Count > 100)
                        state.History.RemoveRange(0, state.History.Count - 100);
                    Store.Save(state);
                    Current = candidate;
                    LastError = null;
                }
                catch
                {
                    try
                    {
                        candidate.Call("Stop");
                    }
                    finally
                    {
                        if (previous != null)
                            previous.Call("Configure", ConfigureCallback);
                    }
                    throw;
                }
            }
        }

        public bool WouldLoad(UpdateManifest m)
        {
            return !cache.ContainsKey(m.Sha256);
        }

        public bool IsNewer(UpdateManifest m)
        {
            if (Current == null)
                return true;
            int order = System
                .Version.Parse(m.Version)
                .CompareTo(System.Version.Parse(Current.Manifest.Version));
            return order > 0
                || order == 0
                    && String.CompareOrdinal(m.CreatedUtc, Current.Manifest.CreatedUtc) > 0;
        }

        public void Rollback(Func<bool> safe)
        {
            var state = Store.Read();
            if (String.IsNullOrEmpty(state.Previous))
                throw new InvalidOperationException("Предыдущей версии нет.");
            var previous = Store.Get(state.Previous);
            if (previous.Channel != state.Channel)
                throw new InvalidOperationException(
                    "Для отката сначала выберите канал " + previous.Channel + "."
                );
            Activate(previous.Id, true, safe);
        }
    }
}
