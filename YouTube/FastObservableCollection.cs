using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace YouTube
{
    // The first page goes in with a single Reset. Pages added later are reported card by card: a
    // Reset there makes the list throw away and build again every card it already shows, which on
    // a phone freezes the scroll for longer with each page. Layout still runs once per frame.
    public sealed class FastObservableCollection<T> : ObservableCollection<T>
    {
        public void AddRange(IEnumerable<T> values)
        {
            if (values == null)
            {
                return;
            }

            if (Count > 0)
            {
                foreach (var value in values)
                    Add(value);
                return;
            }

            CheckReentrancy();
            var changed = false;
            foreach (var value in values)
            {
                Items.Add(value);
                changed = true;
            }

            if (changed)
            {
                RaiseReset();
            }
        }

        public void ReplaceAll(IEnumerable<T> values)
        {
            CheckReentrancy();
            Items.Clear();
            if (values != null)
            {
                foreach (var value in values)
                {
                    Items.Add(value);
                }
            }

            RaiseReset();
        }

        private void RaiseReset()
        {
            OnPropertyChanged(new PropertyChangedEventArgs("Count"));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Reset));
        }
    }
}
