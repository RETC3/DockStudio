using System;
using System.Collections.Generic;
using System.Linq;

namespace DockPost.Engine.Calendars
{
    /// <summary>Affianca gli appuntamenti che si sovrappongono nello stesso giorno.</summary>
    public static class EventLayout
    {
        /// <summary>
        /// Per ogni intervallo, la colonna e quante colonne ha il suo gruppo. Un gruppo sono gli intervalli legati da
        /// sovrapposizioni; chi finisce quando l'altro comincia non si sovrappone.
        /// </summary>
        public static (int Column, int Columns)[] Arrange(IReadOnlyList<(DateTime Start, DateTime End)> items)
        {
            var result = new (int Column, int Columns)[items.Count];
            var group = new List<int>();
            var ends = new List<DateTime>();
            void Close()
            {
                foreach (var i in group) result[i].Columns = ends.Count;
                group.Clear();
                ends.Clear();
            }
            foreach (var i in Enumerable.Range(0, items.Count).OrderBy(i => items[i].Start).ThenByDescending(i => items[i].End))
            {
                var (start, end) = items[i];
                if (ends.Count > 0 && ends.Max() <= start) Close();
                int column = ends.FindIndex(e => e <= start);
                if (column < 0) { column = ends.Count; ends.Add(end); } else ends[column] = end;
                result[i].Column = column;
                group.Add(i);
            }
            Close();
            return result;
        }
    }
}
