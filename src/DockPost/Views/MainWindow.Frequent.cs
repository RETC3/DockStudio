using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using DockPost.Mail;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>Riquadro del gruppo Sposta: le tre cartelle in cui si sposta più spesso, da usare con un clic.</summary>
    public sealed partial class MainWindow
    {
        private const int FrequentCount = 3;
        /// <summary>Con il nastro così stretto il riquadro non c'è: le stesse cartelle stanno in cima al menu Sposta.</summary>
        private const int BoxHiddenLevel = 4;

        private StackPanel? _moveBox;
        private string? _moveBoxShown;

        /// <summary>Conta uno spostamento riuscito (dal riquadro, dal menu o trascinando).</summary>
        private void RememberMove(long folderId)
        {
            if (_mail.Store.FolderById(folderId) is not { } folder) return;
            var key = FolderTree.Key(folder);
            var targets = App.Settings.MoveTargets;
            if (targets.FirstOrDefault(t => t.Folder == key) is { } known) known.Count++;
            else targets.Add(new MoveTarget { Folder = key, Count = 1 });
            App.SettingsStore.Save(App.Settings);
            UpdateMoveBox();
        }

        /// <summary>
        /// Le cartelle più usate di un account. A parità resta davanti quella che c'era già, così i pulsanti non si
        /// scambiano di posto a ogni clic.
        /// </summary>
        private IReadOnlyList<FolderInfo> FrequentFolders(string accountId)
        {
            var folders = _mail.Store.Folders(accountId).Where(f => f.Kind != FolderKind.Outbox).GroupBy(FolderTree.Key).ToDictionary(g => g.Key, g => g.First());
            return App.Settings.MoveTargets.Where(t => folders.ContainsKey(t.Folder)).OrderByDescending(t => t.Count)
                .Take(FrequentCount).Select(t => folders[t.Folder]).ToList();
        }

        private Control MoveBox()
        {
            _moveBox = new StackPanel { Width = 132 };
            _moveBoxShown = null;
            var box = new Border { Child = _moveBox, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(2), Margin = new Thickness(2, 0), Height = RibbonHeight, VerticalAlignment = VerticalAlignment.Top };
            box.Bind(Border.BorderBrushProperty, box.GetResourceObservable("DockLine"));
            return box;
        }

        private void UpdateMoveBox()
        {
            if (_moveBox == null) return;
            var rows = SelectedRows;
            var accounts = rows.Select(r => _mail.AccountOfFolder(r.FolderId)?.Id).Distinct().ToList();
            // senza messaggi scelti si vedono (spente) le cartelle dell'account aperto
            var account = accounts.Count > 0 ? accounts[0] : _source?.AccountId ?? _mail.Accounts.All.FirstOrDefault()?.Id;
            var folders = account == null ? Array.Empty<FolderInfo>() : FrequentFolders(account);
            bool outbox = rows.Any(r => _mail.Store.FolderById(r.FolderId)?.Kind == FolderKind.Outbox);
            bool Can(FolderInfo f) => accounts.Count == 1 && !outbox && rows.Any(r => r.FolderId != f.Id);

            var state = string.Join("\n", folders.Select(f => f.Id + "|" + FolderTitle(f) + "|" + Can(f)));
            if (state == _moveBoxShown) return;
            _moveBoxShown = state;
            _moveBox.Children.Clear();
            foreach (var f in folders)
            {
                var title = FolderTitle(f);
                var b = Small(FolderGlyph(f.Kind), title, null);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.Height = 21;
                b.IsEnabled = Can(f);
                var label = (UiTextBlock)((StackPanel)b.Content!).Children[1];
                label.MaxWidth = 98;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                var tip = accounts.Count > 1 ? T("move.manyAccounts") : F("move.boxTip", title);
                ToolTip.SetTip(b, tip);
                ToolTip.SetShowOnDisabled(b, true);
                Avalonia.Automation.AutomationProperties.SetName(b, F("move.boxTip", title));
                b.Click += async (_, _) =>
                {
                    if (SelectedRows is { Count: > 0 } chosen) await MoveRows(chosen, f, () => AfterRemoval(_moveFrom));
                };
                _moveBox.Children.Add(b);
            }
            if (folders.Count == 0)
                _moveBox.Children.Add(new UiTextBlock { Text = T("move.frequentHint"), FontSize = 11, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 4) });
        }

        internal IReadOnlyList<Button> MoveBoxForChecks => _moveBox?.Children.OfType<Button>().ToList() ?? new List<Button>();
    }
}
