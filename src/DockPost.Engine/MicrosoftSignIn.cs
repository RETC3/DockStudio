using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Client;

namespace DockPost.Engine
{
    /// <summary>Serve di nuovo l'accesso dell'utente (password cambiata, accesso revocato, token scaduto).</summary>
    public enum ConsentProblem { Refused, Administrator, OtherAccount, Other }

    /// <summary>Il permesso per il calendario non è arrivato.</summary>
    public sealed class CalendarConsentException : Exception
    {
        public CalendarConsentException(ConsentProblem problem, string message, Exception? inner = null) : base(message, inner) => Problem = problem;
        public ConsentProblem Problem { get; }
    }

    public sealed class SignInRequiredException : Exception
    {
        public SignInRequiredException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>
    /// Accesso con l'account Microsoft (Outlook.com, Hotmail, Live, Microsoft 365) per IMAP e SMTP con OAuth 2.0.
    /// L'accesso avviene nel browser predefinito: DockPost non vede mai la password. I token stanno in una cache
    /// che l'app cifra (su Windows con DPAPI) tramite <see cref="LoadCache"/> e <see cref="SaveCache"/>.
    /// Serve l'ID di un'app registrata in Microsoft Entra (client pubblico, account aziendali e personali,
    /// URI di reindirizzamento http://localhost): costante <see cref="DefaultClientId"/> o variabile
    /// d'ambiente DOCKPOST_MS_CLIENT_ID.
    /// </summary>
    public sealed class MicrosoftSignIn
    {
        /// <summary>ID (pubblico) dell'app DockPost registrata in Microsoft Entra: client pubblico, account aziendali e personali, URI http://localhost.</summary>
        public const string DefaultClientId = "e6a44a67-c777-4263-a694-f392c109e11e";

        /// <summary>Lettura della posta con IMAP (e rinnovo dei token senza rientrare).</summary>
        public static readonly string[] Scopes =
        {
            "https://outlook.office.com/IMAP.AccessAsUser.All",
            "offline_access",
        };

        /// <summary>
        /// Invio con Microsoft Graph invece che con SMTP: funziona anche dove l'SMTP autenticato è spento (molti tenant
        /// Microsoft 365) e Graph salva da sé la copia in Posta inviata. Si chiede insieme all'accesso.
        /// </summary>
        public static readonly string[] GraphScopes = { "https://graph.microsoft.com/Mail.Send" };

        /// <summary>Calendario: si chiede a parte, solo a chi lo collega, così la posta non ne dipende.</summary>
        public static readonly string[] CalendarScopes = { "https://graph.microsoft.com/Calendars.ReadWrite" };

        private readonly IPublicClientApplication? _app;

        public MicrosoftSignIn(Func<byte[]?> loadCache, Action<byte[]> saveCache, string? clientId = null)
        {
            LoadCache = loadCache;
            SaveCache = saveCache;
            ClientId = clientId ?? Environment.GetEnvironmentVariable("DOCKPOST_MS_CLIENT_ID") ?? DefaultClientId;
            if (!IsConfigured) return;
            _app = PublicClientApplicationBuilder.Create(ClientId)
                .WithAuthority(AadAuthorityAudience.AzureAdAndPersonalMicrosoftAccount)
                .WithRedirectUri("http://localhost")
                .WithClientName("DockPost")
                .Build();
            _app.UserTokenCache.SetBeforeAccess(args =>
            {
                var data = LoadCache();
                if (data != null) args.TokenCache.DeserializeMsalV3(data);
            });
            _app.UserTokenCache.SetAfterAccess(args =>
            {
                if (args.HasStateChanged) SaveCache(args.TokenCache.SerializeMsalV3());
            });
        }

        public string ClientId { get; }
        public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId);
        public Func<byte[]?> LoadCache { get; }
        public Action<byte[]> SaveCache { get; }

        /// <summary>Apre il browser per l'accesso; restituisce l'indirizzo con cui l'utente è entrato.</summary>
        public async Task<string> SignInAsync(string? loginHint, CancellationToken cancel)
        {
            var app = _app ?? throw new InvalidOperationException("Microsoft sign-in is not configured (client ID).");
            var builder = app.AcquireTokenInteractive(Scopes)
                .WithExtraScopesToConsent(GraphScopes)
                .WithUseEmbeddedWebView(false)
                .WithPrompt(Prompt.SelectAccount);
            if (!string.IsNullOrWhiteSpace(loginHint)) builder = builder.WithLoginHint(loginHint);
            var result = await builder.ExecuteAsync(cancel);
            return result.Account.Username;
        }

        /// <summary>Token per IMAP/SMTP senza chiedere nulla; <see cref="SignInRequiredException"/> se serve rientrare.</summary>
        public Task<string> AccessTokenAsync(string email, CancellationToken cancel) => TokenAsync(email, Scopes, cancel);

        /// <summary>Token per l'invio con Microsoft Graph; <see cref="SignInRequiredException"/> se manca il consenso (accessi fatti prima di questa versione).</summary>
        public Task<string> GraphTokenAsync(string email, CancellationToken cancel) => TokenAsync(email, GraphScopes, cancel);

        /// <summary>Token per il calendario; <see cref="SignInRequiredException"/> se manca il consenso.</summary>
        public Task<string> CalendarTokenAsync(string email, CancellationToken cancel) => TokenAsync(email, CalendarScopes, cancel);

        /// <summary>Apre il browser per permettere a DockPost il calendario di questo account; <see cref="CalendarConsentException"/> se non riesce.</summary>
        public async Task ConsentCalendarAsync(string email, CancellationToken cancel)
        {
            var app = _app ?? throw new InvalidOperationException("Microsoft sign-in is not configured (client ID).");
            // già permesso (scollegato e ricollegato): non serve il browser
            try { await TokenAsync(email, CalendarScopes, cancel); return; } catch (SignInRequiredException) { }
            static bool Is(IAccount a, string name) => string.Equals(a.Username, name, StringComparison.OrdinalIgnoreCase);
            var before = (await app.GetAccountsAsync()).Select(a => a.Username).ToList();
            try
            {
                var result = await app.AcquireTokenInteractive(CalendarScopes).WithUseEmbeddedWebView(false).WithLoginHint(email).ExecuteAsync(cancel);
                if (Is(result.Account, email)) return;
                // entrati con un altro account: non deve restare in memoria se prima non c'era
                if (!before.Any(b => Is(result.Account, b))) await app.RemoveAsync(result.Account);
                throw new CalendarConsentException(ConsentProblem.OtherAccount, result.Account.Username);
            }
            catch (MsalException ex)
            {
                cancel.ThrowIfCancellationRequested();
                bool administrator = new[] { "AADSTS90094", "AADSTS90095", "AADSTS65001", "AADSTS900941", "AADSTS900971" }.Any(ex.Message.Contains);
                throw new CalendarConsentException(administrator ? ConsentProblem.Administrator : ex.ErrorCode is "access_denied" or "authentication_canceled" ? ConsentProblem.Refused : ConsentProblem.Other, ex.Message, ex);
            }
        }

        private async Task<string> TokenAsync(string email, string[] scopes, CancellationToken cancel)
        {
            var app = _app ?? throw new SignInRequiredException("Microsoft sign-in is not configured.");
            var accounts = await app.GetAccountsAsync();
            var account = accounts.FirstOrDefault(a => string.Equals(a.Username, email, StringComparison.OrdinalIgnoreCase));
            if (account == null) throw new SignInRequiredException("No saved sign-in for " + email);
            try
            {
                var result = await app.AcquireTokenSilent(scopes, account).ExecuteAsync(cancel);
                return result.AccessToken;
            }
            catch (MsalUiRequiredException ex)
            {
                throw new SignInRequiredException(ex.Message, ex);
            }
        }

        public async Task SignOutAsync(string email)
        {
            if (_app == null) return;
            foreach (var a in (await _app.GetAccountsAsync()).Where(a => string.Equals(a.Username, email, StringComparison.OrdinalIgnoreCase)))
                await _app.RemoveAsync(a);
        }
    }
}
