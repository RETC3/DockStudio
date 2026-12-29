using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DockPost.Views
{
    /// <summary>
    /// Icone a linea dei caratteri di sistema di Windows (Segoe Fluent Icons su Windows 11, Segoe MDL2 Assets su
    /// Windows 10): nitide a ogni dimensione e già nello stile del sistema.
    /// </summary>
    public static class Icons
    {
        /// <summary>Pennello di Copia formato: i caratteri di sistema non ce l'hanno.</summary>
        public static Control Brush(double size)
        {
            var path = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M6.5,6 V2.5 A1.5,1.5 0 0 1 9.5,2.5 V6 H13 V9 H3 V6 Z M3.6,9 L2.5,14.5 H13.5 L12.4,9 M6.5,14.5 V12 M9.5,14.5 V11.5"),
                StrokeThickness = 1.2, StrokeJoin = PenLineJoin.Round, Width = 16, Height = 16,
            };
            path.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, path.GetResourceObservable("DockText"));
            return new Viewbox { Child = path, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        }

        public static readonly FontFamily Font = new("Segoe Fluent Icons, Segoe MDL2 Assets");

        public const string Mail = "";
        public const string NewMail = "";
        public const string Delete = "";
        public const string Archive = "";
        public const string Junk = "";
        public const string Move = "";
        public const string Reply = "";
        public const string ReplyAll = "";
        public const string Forward = "";
        public const string Read = "";
        public const string Flag = "";
        public const string Filter = "";
        public const string Sync = "";
        public const string Settings = "";
        public const string Theme = "";
        public const string Search = "";
        public const string ChevronDown = "";
        public const string ChevronRight = "";
        public const string ChevronLeft = "";
        public const string Add = "";
        public const string Paste = "";
        /// <summary>Appunti con la lettera: solo il testo.</summary>
        public const string PasteValues = "\uE8D2";
        public const string Copy = "";
        public const string Cut = "";
        public const string Folder = "";
        public const string Inbox = "";
        public const string Sent = "";
        public const string Drafts = "";
        public const string Star = "";
        public const string Attach = "";
        public const string Link = "";
        public const string Picture = "";
        public const string Signature = "";
        public const string Clock = "";
        public const string Contact = "";
        public const string Save = "";
        public const string OpenWindow = "";
        public const string Bold = "";
        public const string Italic = "";
        public const string Underline = "";
        public const string Bullets = "";
        public const string AlignLeft = "";
        public const string AlignCenter = "";
        public const string AlignRight = "";
        public const string FontColor = "";
        public const string Highlight = "";
        public const string ClearFormat = "";
        public const string Calendar = "";
        public const string Words = "";
        public const string Important = "";
        public const string Down = "";
        public const string Up = "";
        public const string Receipt = "";
        public const string Discard = "";
        public const string Send = "";
        public const string More = "";
        public const string SearchFolder = "";
        public const string Back = "";
        public const string Info = "";
        public const string Print = "";
        public const string Close = "";

        // nastro Home: organizzare la posta
        public const string CalendarDay = "\uE8BF";
        public const string CalendarWeek = "\uE8C0";
        public const string Today = "\uE8D1";
        public const string Undo = "\uE7A7";
        public const string Import = "\uE8B5";
        public const string NewEvent = "\uECC8";
        public const string NewItems = "\uE8F4";
        public const string Ignore = "\uE8D8";
        public const string CleanUp = "\uEA99";
        public const string Block = "\uE8F8";
        public const string QuickStep = "\uE945";
        public const string Category = "\uE8EC";
        public const string CheckMark = "\uE73E";
        public const string Rules = "\uE762";
        public const string Notes = "\uE70F";
        public const string EditPdf = "\uEA90";
        public const string ChevronUp = "\uE70E";

        // nastro Invia/Ricevi
        public const string Outbox = "\uE8BD";
        public const string SendAll = "\uE724";
        public const string RefreshFolder = "\uE72C";
        public const string Groups = "\uE8F1";
        public const string Status = "\uE9D9";
        public const string CancelAll = "\uE711";
        public const string Headers = "\uE8C3";
        public const string Download = "\uE896";
        public const string Unmark = "\uE894";
        public const string Process = "\uE895";
        public const string Preferences = "\uE713";
        public const string Offline = "\uE709";

        // nastro Visualizza
        public const string ChangeView = "\uE8A9";
        public const string ResetView = "\uE777";
        public const string Conversation = "\uE8F2";
        public const string Preview = "\uE8A1";
        public const string People = "\uE716";
        public const string Size = "\uE7B8";
        public const string Subject = "\uE8D2";
        public const string Sort = "\uE8CB";
        public const string Columns = "\uE71D";
        public const string ExpandCollapse = "\uE8C4";
        public const string Spacing = "\uE8FD";
        public const string ReadingPane = "\uE8A0";
        public const string ToDo = "\uE9D5";
        public const string Reminder = "\uEA8F";
        public const string CloseAll = "\uE8BB";
        public const string Focused = "\uE728";
        public const string FlagStart = "\uE787";

        public static TextBlock Glyph(string glyph, double size = 15, IBrush? brush = null)
        {
            var t = new TextBlock
            {
                Text = glyph, FontFamily = Font, FontSize = size,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            };
            if (brush != null) t.Foreground = brush;
            return t;
        }

        /// <summary>Contenuto di un pulsante: icona e testo affiancati, con una freccia se apre un menu.</summary>
        public static StackPanel Label(string glyph, string? text, bool dropDown = false, IBrush? iconBrush = null)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(Glyph(glyph, 15, iconBrush));
            if (text != null) panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            if (dropDown) panel.Children.Add(Glyph(ChevronDown, 9));
            return panel;
        }
    }
}
