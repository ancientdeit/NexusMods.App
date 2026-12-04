using System.Reactive;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Games;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.App.UI.Controls.Trees;
using NexusMods.App.UI.Dialog;
using NexusMods.App.UI.Dialog.Enums;
using NexusMods.App.UI.Resources;
using NexusMods.App.UI.Windows;
using NexusMods.App.UI.WorkspaceSystem;
using NexusMods.UI.Sdk.Icons;
using NexusMods.MnemonicDB.Abstractions;
using NexusMods.Sdk.Loadouts;
using NexusMods.UI.Sdk;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NexusMods.App.UI.Pages.Diff.ApplyDiff;

public class ApplyDiffViewModel : APageViewModel<IApplyDiffViewModel>, IApplyDiffViewModel
{
    private IServiceProvider _serviceProvider;
    private DiffTreeViewModel? _fileTreeViewModel;
    private LoadoutId _loadoutId;

    [Reactive] public IViewModelInterface BodyViewModel { get; set; } = null!;

    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }
    public ReactiveCommand<Unit, Unit> DryRunCommand { get; }

    public ApplyDiffViewModel(IWindowManager windowManager, IServiceProvider serviceProvider) : base(windowManager)
    {
        TabTitle = Language.ApplyDiffViewModel_PageTitle;
        TabIcon = IconValues.ListFilled;

        _serviceProvider = serviceProvider;

        RefreshCommand = ReactiveCommand.Create( () =>
        {
            if (_fileTreeViewModel is null)
            {
                return;
            }

            Refresh(_fileTreeViewModel);
        });
        DryRunCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            var connection = _serviceProvider.GetRequiredService<IConnection>();
            var loadout = Loadout.Load(connection.Db, _loadoutId);
            if (!loadout.IsValid()) return;

            var plan = await Task.Run(() => loadout.InstallationInstance.GetGame().Synchronizer.PreviewSynchronization(loadout));
            var summary = SynchronizationPlanText.Summary(plan);
            if (plan.BlockReason is null && plan.AuthorizationToken is not null)
                summary = summary.Append("Applying unprotected deletions or overwrites requires authorizing the plan through the command line.");

            var dialog = DialogFactory.CreateStandardDialog("Synchronization dry run", new StandardDialogParameters
            {
                Heading = "Planned synchronization",
                Text = string.Join(Environment.NewLine, summary),
                BottomText = string.Join(Environment.NewLine, SynchronizationPlanText.Files(plan)),
            },
            [DialogStandardButtons.Close], DialogWindowSize.Large);
            await windowManager.ShowDialog(dialog, DialogWindowType.Modal);
        });
    }


    public void Initialize(LoadoutId loadoutId)
    {
        _loadoutId = loadoutId;
        _fileTreeViewModel = new DiffTreeViewModel(_loadoutId,
            _serviceProvider.GetRequiredService<ISynchronizerService>(),
            _serviceProvider.GetRequiredService<IConnection>()
        );

        Refresh(_fileTreeViewModel);
    }
    
    private void Refresh(DiffTreeViewModel diffTreeViewModel)
    {
        diffTreeViewModel.Refresh();

        Dispatcher.UIThread.Invoke(() =>
        {
            BodyViewModel = diffTreeViewModel;
        });
    }
}
