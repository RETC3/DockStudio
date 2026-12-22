using System;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Imap;

namespace DockPost.Engine
{
    /// <summary>
    /// Posta che arriva subito, come Outlook con Exchange: una connessione IMAP tutta sua resta aperta sulla Posta in
    /// arrivo e il server avvisa appena arriva un messaggio (IDLE). Se il server non lo sa fare, la si guarda ogni
    /// <see cref="PollInterval"/>. Se la connessione cade (rete, sospensione del PC) si riapre da sola, con attese
    /// sempre più lunghe fino a <see cref="MaxRetryDelay"/>. Chi la usa scarica poi la posta con la connessione normale.
    /// </summary>
    public sealed class InboxWatcher
    {
        private readonly Func<CancellationToken, Task<ImapClient>> _connect;

        public InboxWatcher(Func<CancellationToken, Task<ImapClient>> connect) => _connect = connect;

        /// <summary>Senza IDLE: ogni quanto chiedere al server se c'è posta nuova.</summary>
        public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Ogni quanto ricominciare l'attesa IDLE. I server la chiudono dopo 30 minuti, e dopo una sospensione del PC
        /// una connessione morta si scopre solo così: al massimo dopo questo tempo ci si ricollega.
        /// </summary>
        public TimeSpan IdleRestart { get; init; } = TimeSpan.FromMinutes(4);

        public TimeSpan FirstRetryDelay { get; init; } = TimeSpan.FromSeconds(5);
        public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMinutes(2);

        /// <summary>Sono arrivati messaggi nella Posta in arrivo. Arriva dal thread della connessione.</summary>
        public event Action? Arrived;

        /// <summary>Collegato e in ascolto (true), oppure caduto in attesa di riprovare (false).</summary>
        public event Action<bool>? Listening;

        /// <summary>Il server sa avvisare (IDLE), o si controlla a intervalli.</summary>
        public bool UsesIdle { get; private set; }

        public int Connections { get; private set; }

        public async Task RunAsync(CancellationToken cancel)
        {
            int failures = 0;
            while (!cancel.IsCancellationRequested)
            {
                ImapClient? client = null;
                try
                {
                    client = await _connect(cancel);
                    Connections++;
                    var inbox = client.Inbox;
                    await inbox.OpenAsync(FolderAccess.ReadOnly, cancel);
                    int known = inbox.Count;
                    inbox.CountChanged += (_, _) =>
                    {
                        // anche i messaggi tolti cambiano il conteggio: conta solo se cresce
                        int now = inbox.Count;
                        bool more = now > known;
                        known = now;
                        if (more) Arrived?.Invoke();
                    };
                    UsesIdle = client.Capabilities.HasFlag(ImapCapabilities.Idle);
                    failures = 0;
                    Listening?.Invoke(true);
                    while (!cancel.IsCancellationRequested && client.IsConnected)
                    {
                        if (UsesIdle)
                        {
                            using var done = new CancellationTokenSource(IdleRestart);
                            using var both = CancellationTokenSource.CreateLinkedTokenSource(done.Token, cancel);
                            await client.IdleAsync(both.Token, cancel);
                        }
                        else
                        {
                            await Task.Delay(PollInterval, cancel);
                            await client.NoOpAsync(cancel);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception)
                {
                    // rete, password, server: si riprova; gli errori veri li mostra già Invia/Ricevi
                    failures++;
                }
                finally
                {
                    if (client != null)
                    {
                        try { if (client.IsConnected && !cancel.IsCancellationRequested) await client.DisconnectAsync(true, CancellationToken.None); } catch { }
                        client.Dispose();
                    }
                }
                if (cancel.IsCancellationRequested) break;
                Listening?.Invoke(false);
                var wait = TimeSpan.FromTicks(Math.Min(MaxRetryDelay.Ticks, FirstRetryDelay.Ticks * (1L << Math.Clamp(failures - 1, 0, 10))));
                try { await Task.Delay(failures == 0 ? FirstRetryDelay : wait, cancel); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}
