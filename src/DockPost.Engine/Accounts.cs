using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DockPost.Engine
{
    /// <summary>Come si protegge la connessione a un server.</summary>
    public enum Security
    {
        /// <summary>TLS dall'inizio (IMAP 993, SMTP 465).</summary>
        Tls,
        /// <summary>Connessione in chiaro che passa subito a TLS (IMAP 143, SMTP 587).</summary>
        StartTls,
        /// <summary>Nessuna protezione: solo per server di prova sul proprio computer.</summary>
        None,
    }

    /// <summary>Come si accede all'account.</summary>
    public enum AuthKind
    {
        /// <summary>Nome utente e password (per Gmail una password per le app).</summary>
        Password,
        /// <summary>Accesso con l'account Microsoft (OAuth 2.0): Outlook.com, Hotmail, Live, Microsoft 365.</summary>
        Microsoft,
    }

    public sealed record ServerSettings(string Host, int Port, Security Security)
    {
        public override string ToString() => $"{Host}:{Port} ({Security})";
    }

    /// <summary>
    /// Un account di posta. Le password e i token non stanno mai qui: li tiene l'archivio delle credenziali del
    /// sistema (<see cref="ISecretStore"/>), con la chiave <see cref="SecretKey"/>.
    /// </summary>
    public sealed class Account
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>Nome mostrato ai destinatari ("Mario Rossi").</summary>
        public string DisplayName { get; set; } = "";

        public string Email { get; set; } = "";

        /// <summary>Nome utente per IMAP e SMTP: quasi sempre l'indirizzo.</summary>
        public string UserName { get; set; } = "";

        public ServerSettings Imap { get; set; } = new("", 993, Security.Tls);
        public ServerSettings Smtp { get; set; } = new("", 465, Security.Tls);
        public AuthKind Auth { get; set; } = AuthKind.Password;

        /// <summary>Provider riconosciuto ("gmail", "microsoft", ...) o null.</summary>
        public string? ProviderId { get; set; }

        /// <summary>
        /// True se il server mette da sé nella cartella Inviati una copia di quello che si invia (Gmail, Microsoft):
        /// allora DockPost non ne carica un'altra.
        /// </summary>
        public bool ServerSavesSent { get; set; }

        /// <summary>Firma di solo testo fino alla 1.4: all'avvio diventa una firma dell'elenco e qui resta vuota.</summary>
        public string Signature { get; set; } = "";

        /// <summary>Firma messa nei nuovi messaggi (null = nessuna).</summary>
        public string? NewSignatureId { get; set; }

        /// <summary>Firma messa in risposte e inoltri (null = nessuna).</summary>
        public string? ReplySignatureId { get; set; }

        /// <summary>Quanti giorni di posta scaricare la prima volta per ogni cartella (0 = tutta).</summary>
        public int DaysToKeep { get; set; } = 90;

        /// <summary>I periodi tra cui scegliere: 30 e 90 giorni, uno, due e tre anni, tutta la posta.</summary>
        public static readonly IReadOnlyList<int> Periods = new[] { 30, 90, 365, 730, 1095, 0 };

        /// <summary>
        /// Preferenze download: true = solo le intestazioni (il contenuto si scarica aprendo il messaggio o con
        /// "Elabora intestazioni contrassegnate"); false = anche i messaggi completi, in sottofondo.
        /// </summary>
        public bool HeadersOnly { get; set; }

        /// <summary>
        /// Archivio che sta solo su questo computer (le mail importate da un file PST): nessun server, niente da
        /// sincronizzare né da inviare. Ha solo un nome (<see cref="DisplayName"/>).
        /// </summary>
        public bool Local { get; set; }

        /// <summary>Come si chiama nel riquadro delle cartelle.</summary>
        [JsonIgnore]
        public string Label => Local ? DisplayName : Email;

        [JsonIgnore]
        public string SecretKey => "DockPost/" + Id;

        [JsonIgnore]
        public string Title => Local ? DisplayName : string.IsNullOrWhiteSpace(DisplayName) ? Email : $"{DisplayName} <{Email}>";
    }

    /// <summary>
    /// Elenco degli account salvato in accounts.json (senza segreti). Gli archivi locali stanno a parte
    /// (<see cref="Archives"/>, in archives.json): chi sincronizza, invia o mette le firme vede solo gli account veri.
    /// </summary>
    public sealed class AccountList
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        private readonly string _path;
        private readonly string _archivesPath;
        private readonly List<Account> _items, _archives;

        public AccountList(string path)
        {
            _path = path;
            _archivesPath = Path.Combine(Path.GetDirectoryName(path) ?? "", "archives.json");
            _items = Load(_path);
            _archives = Load(_archivesPath);
            foreach (var a in _archives) a.Local = true;
        }

        private static List<Account> Load(string path)
        {
            try
            {
                if (File.Exists(path)) return JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(path), Options) ?? new();
            }
            catch
            {
                // file illeggibile: lo si tiene da parte e si riparte senza account, invece di perderlo
                try { File.Copy(path, path + ".damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: false); } catch { }
            }
            return new();
        }

        /// <summary>Gli account veri, con un server.</summary>
        public IReadOnlyList<Account> Items => _items;

        /// <summary>Gli archivi solo su questo computer.</summary>
        public IReadOnlyList<Account> Archives => _archives;

        /// <summary>Account e poi archivi, nell'ordine del riquadro delle cartelle.</summary>
        public IEnumerable<Account> All => _items.Concat(_archives);

        /// <summary>Un account o un archivio.</summary>
        public Account? Find(string id) => _items.FirstOrDefault(a => a.Id == id) ?? _archives.FirstOrDefault(a => a.Id == id);

        public void Add(Account account)
        {
            var list = account.Local ? _archives : _items;
            list.RemoveAll(a => a.Id == account.Id);
            list.Add(account);
            Save();
        }

        public void Remove(string id)
        {
            _items.RemoveAll(a => a.Id == id);
            _archives.RemoveAll(a => a.Id == id);
            Save();
        }

        public void Save()
        {
            Write(_path, _items);
            if (_archives.Count > 0 || File.Exists(_archivesPath)) Write(_archivesPath, _archives);
        }

        private static void Write(string path, List<Account> items)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(items, Options));
            File.Move(temp, path, overwrite: true);
        }
    }

    /// <summary>Dove stanno password e token: il Gestore credenziali di Windows, il Portachiavi del Mac...</summary>
    public interface ISecretStore
    {
        string? Read(string key);
        void Write(string key, string secret);
        void Delete(string key);
    }

    /// <summary>Segreti solo in memoria: per i controlli e quando l'utente non vuole ricordarli.</summary>
    public sealed class MemorySecretStore : ISecretStore
    {
        private readonly Dictionary<string, string> _items = new();
        public string? Read(string key) => _items.TryGetValue(key, out var v) ? v : null;
        public void Write(string key, string secret) => _items[key] = secret;
        public void Delete(string key) => _items.Remove(key);
    }
}
