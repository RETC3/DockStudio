using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Media;
using DockPost.Editor;
using DockPost.Engine;
using Run = DockPost.Editor.Run;

namespace DockPost.Mail
{
    /// <summary>Un pezzo di testo di una firma salvata, con il suo stile (i colori come #RRGGBB).</summary>
    public sealed class SignatureRun
    {
        public string Text { get; set; } = "";
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public bool Strike { get; set; }
        public string? Color { get; set; }
        public string? Highlight { get; set; }
        public string? Font { get; set; }
        public double? Size { get; set; }
        public string? Link { get; set; }
    }

    /// <summary>Un paragrafo di una firma salvata: testo a pezzi, oppure un'immagine.</summary>
    public sealed class SignaturePara
    {
        public List<SignatureRun> Runs { get; set; } = new();
        public TextAlignment Align { get; set; }
        public ListKind List { get; set; }
        public int Indent { get; set; }
        public byte[]? Image { get; set; }
        public string? ImageName { get; set; }
        public string? ImageType { get; set; }
        public double? ImageWidth { get; set; }
        public bool ImageBeside { get; set; }
        public bool BesideRule { get; set; }
        public bool Beside { get; set; }
    }

    /// <summary>Una firma con il suo nome, com'è scritta nell'editor (formattazione e immagini comprese).</summary>
    public sealed class Signature
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";
        public List<SignaturePara> Paras { get; set; } = new();

        /// <summary>Copia da modificare: i paragrafi si sostituiscono tutti insieme, quindi basta copiarne l'elenco.</summary>
        public Signature Copy() => new() { Id = Id, Name = Name, Paras = Paras.ToList() };

        public RichDocument ToDocument() => RichDocument.FromParas(Paras.Select(p =>
        {
            var para = new Para
            {
                Align = p.Align, List = p.List, Indent = p.Indent, Image = p.Image, ImageWidth = p.ImageWidth,
                ImageBeside = p.ImageBeside, BesideRule = p.BesideRule, Beside = p.Beside,
                Runs = p.Runs.Select(r => new Run(r.Text, new RunStyle(r.Bold, r.Italic, r.Underline, r.Strike,
                    Parse(r.Color), Parse(r.Highlight), r.Font, r.Size, r.Link))).ToList(),
            };
            if (p.ImageName != null) para.ImageName = p.ImageName;
            if (p.ImageType != null) para.ImageType = p.ImageType;
            para.Normalize();
            return para;
        }));

        public static List<SignaturePara> FromParas(IEnumerable<Para> paras) => paras.Select(p => new SignaturePara
        {
            Align = p.Align, List = p.List, Indent = p.Indent,
            Image = p.Image, ImageWidth = p.ImageWidth,
            ImageBeside = p.ImageBeside, BesideRule = p.BesideRule, Beside = p.Beside,
            ImageName = p.Image == null ? null : p.ImageName, ImageType = p.Image == null ? null : p.ImageType,
            Runs = p.Runs.Select(r => new SignatureRun
            {
                Text = r.Text, Bold = r.Style.Bold, Italic = r.Style.Italic, Underline = r.Style.Underline, Strike = r.Style.Strike,
                Color = Hex(r.Style.Color), Highlight = Hex(r.Style.Highlight), Font = r.Style.Font, Size = r.Style.Size, Link = r.Style.Link,
            }).ToList(),
        }).ToList();

        private static Color? Parse(string? hex) => hex != null && Color.TryParse(hex, out var c) ? c : null;
        private static string? Hex(Color? color) => color is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : null;
    }

    /// <summary>
    /// Le firme, comuni a tutti gli account, salvate in signatures.json. Quale usare nei nuovi messaggi e nelle
    /// risposte lo dice ogni account (<see cref="Account.NewSignatureId"/>, <see cref="Account.ReplySignatureId"/>).
    /// </summary>
    public sealed class SignatureList
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
            Converters = { new JsonStringEnumConverter() },
        };

        private readonly string _path;
        private readonly List<Signature> _items = new();

        public SignatureList(string path)
        {
            _path = path;
            try
            {
                if (File.Exists(path))
                    _items.AddRange(JsonSerializer.Deserialize<List<Signature>>(File.ReadAllText(path), Options) ?? new());
            }
            catch
            {
                // file illeggibile: lo si tiene da parte, come per gli account
                try { File.Copy(path, path + ".damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: false); } catch { }
            }
        }

        public IReadOnlyList<Signature> Items => _items;

        public Signature? Find(string? id) => id == null ? null : _items.FirstOrDefault(s => s.Id == id);

        /// <summary>La firma predefinita dell'account per i nuovi messaggi, o per risposte e inoltri.</summary>
        public Signature? For(Account? account, bool response) => Find(response ? account?.ReplySignatureId : account?.NewSignatureId);

        public void Replace(IEnumerable<Signature> items)
        {
            var list = items.ToList();
            _items.Clear();
            _items.AddRange(list);
            Save();
        }

        private void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_items, Options));
            File.Move(temp, _path, overwrite: true);
        }

        /// <summary>Contenuto come testo, per vedere se una firma è stata ritoccata nel messaggio.</summary>
        public static string Fingerprint(IEnumerable<Para> paras) => JsonSerializer.Serialize(Signature.FromParas(paras), Options);

        /// <summary>
        /// La firma di solo testo che ogni account aveva fino alla 1.4 diventa una firma dell'elenco, usata nei nuovi
        /// messaggi come prima.
        /// </summary>
        public void Migrate(AccountList accounts)
        {
            var old = accounts.Items.Where(a => a.Signature.Length > 0).ToList();
            if (old.Count == 0) return;
            foreach (var account in old)
            {
                var id = "account-" + account.Id;
                if (Find(id) == null)
                {
                    var wanted = string.IsNullOrWhiteSpace(account.DisplayName) ? account.Email : account.DisplayName;
                    var name = wanted;
                    for (int n = 2; _items.Any(s => string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase)); n++) name = $"{wanted} ({n})";
                    _items.Add(new Signature { Id = id, Name = name, Paras = Signature.FromParas(RichDocument.FromPlainText(account.Signature).Paras) });
                }
                account.NewSignatureId ??= id;
            }
            try
            {
                // prima le firme, poi gli account: se qualcosa va storto si riprova al prossimo avvio
                Save();
                foreach (var account in old) account.Signature = "";
                accounts.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
