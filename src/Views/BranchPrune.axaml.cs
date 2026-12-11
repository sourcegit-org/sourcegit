using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace SourceGit.Views
{
    // [wxd-gaming] 新增：分支剪裁弹窗的视图，由 ViewModels.BranchPrune 按类名约定自动创建。
    // 分组里的按钮 DataContext 是 BranchPruneRemote，所以要沿可视树找回弹窗 VM，再把分组传过去。
    // en: View for the prune popup, created from ViewModels.BranchPrune by the naming convention. Buttons
    // inside a group carry BranchPruneRemote as DataContext, so the popup view model is looked up through
    // the visual tree before the group is handed to it.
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
