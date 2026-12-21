using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace SourceGit.Views
{
    public partial class BranchPrune : UserControl
    {
        public BranchPrune()
        {
            InitializeComponent();
        }

        private void OnReloadAll(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.BranchPrune vm)
                vm.ReloadAll();
        }

        private void OnReload(object sender, RoutedEventArgs e)
        {
            WithGroup(sender, (vm, group) => vm.Reload(group));
        }

        private void OnCancelReload(object sender, RoutedEventArgs e)
        {
            WithGroup(sender, (vm, group) => vm.CancelReload(group));
        }

        private void OnCheckAll(object sender, RoutedEventArgs e)
        {
            WithGroup(sender, (_, group) => group.CheckAll(true));
        }

        private void OnInvert(object sender, RoutedEventArgs e)
        {
            WithGroup(sender, (_, group) => group.Invert());
        }

        private static void WithGroup(object sender, Action<ViewModels.BranchPrune, ViewModels.BranchPruneRemote> action)
        {
            if (sender is not Visual visual ||
                visual.DataContext is not ViewModels.BranchPruneRemote group ||
                visual.FindAncestorOfType<BranchPrune>() is not { DataContext: ViewModels.BranchPrune vm })
                return;

            action(vm, group);
        }
    }
}
