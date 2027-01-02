using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace SourceGit.Views
{
    public class ListBoxEx : ListBox
    {
        protected override Type StyleKeyOverride => typeof(ListBox);

        protected override bool ShouldTriggerSelection(Visual selectable, KeyEventArgs e)
        {
            // Containers process selection before the key reaches this list.
            return e.Key is not (Key.Enter or Key.Space) && base.ShouldTriggerSelection(selectable, e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter || e.Key == Key.Space)
                return;

            base.OnKeyDown(e);
        }

        protected void Select(object item)
        {
            SelectedItem = item;
            ScrollIntoView(item);
            ContainerFromItem(item)?.Focus();
        }
    }
}
