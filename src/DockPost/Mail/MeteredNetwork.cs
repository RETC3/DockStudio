using System;
using System.Net.NetworkInformation;
using System.Threading;

namespace DockPost.Mail
{
    /// <summary>Cosa fare quando la connessione è a consumo.</summary>
    public enum MeteredChoice { Ask, Download, Hold }

    /// <summary>
    /// Tiene d'occhio se la connessione è a consumo. Finché non si è scelto, o con "Non scaricare", la posta non si
    /// scarica da sola; Invia/Ricevi fatto a mano, l'invio e i messaggi aperti funzionano sempre.
    /// </summary>
    public sealed class MeteredNetwork : IDisposable
    {
        private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);
        private readonly Func<bool> _metered;
        private readonly Func<MeteredChoice> _choice;
        private readonly object _gate = new();
        private Timer? _timer;

        public MeteredNetwork(Func<bool> metered, Func<MeteredChoice> choice) => (_metered, _choice) = (metered, choice);

        public bool IsMetered { get; private set; }

        /// <summary>Lo scaricamento automatico è fermo.</summary>
        public bool Holding { get; private set; }

        /// <summary>Fermo in attesa che si scelga.</summary>
        public bool NeedsAnswer => Holding && _choice() == MeteredChoice.Ask;

        /// <summary>La rete o la scelta è cambiata. Arriva da qualsiasi thread.</summary>
        public event Action? Changed;

        /// <summary>Legge subito la rete e poi la segue: Windows avvisa dei cambi, ma non di una rete segnata a consumo dopo.</summary>
        public void Start()
        {
            Refresh();
            _timer = new Timer(_ => Refresh(), null, Every, Every);
            NetworkChange.NetworkAddressChanged += OnNetwork;
        }

        private void OnNetwork(object? sender, EventArgs e)
        {
            // la rete nuova impiega un attimo a dire il suo costo
            try { _timer?.Change(TimeSpan.FromSeconds(2), Every); } catch (ObjectDisposedException) { }
        }

        public void Refresh()
        {
            lock (_gate)
            {
                bool metered = _metered();
                bool holding = metered && _choice() != MeteredChoice.Download;
                if (metered == IsMetered && holding == Holding) return;
                (IsMetered, Holding) = (metered, holding);
            }
            Changed?.Invoke();
        }

        public void Dispose()
        {
            NetworkChange.NetworkAddressChanged -= OnNetwork;
            _timer?.Dispose();
        }
    }
}
