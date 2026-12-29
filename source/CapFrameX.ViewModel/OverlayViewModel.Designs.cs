using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.EventAggregation.Messages;
using Microsoft.Extensions.Logging;
using Prism.Commands;
using Prism.Events;

namespace CapFrameX.ViewModel
{
    public partial class OverlayViewModel
    {
        private IOverlayDesignService _designService;
        private OverlayDesignInfo _selectedDesign;
        private Exception _designActionError;
        private string _designStatusLanguage = CxLang.Instance.UiLanguage;
        private int _selectedOverlayTabIndex;
        private OverlayDesignInfo _pendingDesignDeletion;
        private bool _isDeleteDesignDialogOpen;

        public IReadOnlyList<OverlayDesignInfo> SavedDesigns => _designService?.Profiles ?? Array.Empty<OverlayDesignInfo>();
        public string DesignStatus => _designActionError == null ? _designService?.Status ?? string.Empty
            : OverlayDesignText.ExceptionMessage(_designActionError);
        // "Row overlay · In-game" repeats what the page shows; only a message is worth a line.
        public bool ShowDesignStatus => _designActionError != null || _designService?.HasStatusMessage == true;
        public bool HasActiveDesign => _designService?.IsEnabled == true;
        public bool IsTileOverlayAvailable => OverlayModeHook || OverlayModeHookFree;
        // The tile profile the overlay shows right now, whatever the list has selected: the active profile
        // while a CapFrameX renderer draws it, none for the row overlay (RTSS always draws rows).
        public string ShownDesignId => HasActiveDesign && IsTileOverlayAvailable ? _designService.ActiveProfileId : null;
        public bool IsTileOverlayTabVisible => IsTileOverlayAvailable && IsTileOverlayEnabled;
        public bool CanUseDesign => IsTileOverlayAvailable && _designService?.CanActivate == true;
        public bool HasSavedDesigns => SavedDesigns.Count > 0;
        public bool ShowDesignRecoveryActions => IsTileOverlayAvailable && !HasActiveDesign
            && (!HasSavedDesigns || _designActionError != null);
        public bool CanToggleOverlayMode => !IsDeleteDesignDialogOpen
            && (HasActiveDesign || (CanUseDesign && PreferredTileOverlayProfile != null));
        public bool IsTileOverlayEnabled
        {
            get => HasActiveDesign;
            set
            {
                if (value != HasActiveDesign && CanToggleOverlayMode)
                    SetTileOverlay(value, showOverlay: true);

                if (value != HasActiveDesign)
                {
                    // WPF ignores source notifications while writing a TwoWay binding.
                    // Re-read the actual service state after a rejected or failed change.
                    var dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
                    _ = dispatcher.BeginInvoke(DispatcherPriority.DataBind,
                        new Action(() => RaisePropertyChanged(nameof(IsTileOverlayEnabled))));
                }
            }
        }

        private void SetTileOverlay(bool isEnabled, bool showOverlay)
        {
            if (isEnabled)
            {
                SelectedDesign = PreferredTileOverlayProfile;
                UseSelectedDesign(showOverlay);
            }
            else UseClassicOverlayCommand.Execute();
        }

        // A capture can hide the overlay on its own thread while the profile is being read,
        // so the hotkey must never show it.
        private void SwitchOverlayModeByHotkey()
        {
            if (!IsOverlayActive || _captureManager?.IsBusy == true || !CanToggleOverlayMode)
                return;

            SetTileOverlay(!HasActiveDesign, showOverlay: false);
            if (_designActionError != null)
                _logger?.LogWarning(_designActionError, "The hotkey could not switch the overlay mode.");
        }

        public int SelectedOverlayTabIndex
        {
            get => _selectedOverlayTabIndex;
            set
            {
                int selected = value == 0 || value == 1 ? (IsTileOverlayTabVisible ? 1 : 0) : value;
                if (!SetProperty(ref _selectedOverlayTabIndex, selected) && selected != value)
                    RaisePropertyChanged();
                if (selected != 1) IsDeleteDesignDialogOpen = false;
            }
        }
        public OverlayDesignInfo SelectedDesign
        {
            get => _selectedDesign;
            set
            {
                if (SetProperty(ref _selectedDesign, value))
                {
                    UseDesignCommand?.RaiseCanExecuteChanged();
                    RaiseOverlayModeToggleProperties();
                }
            }
        }

        // Returning to Tile mode restores the last runtime choice independently of list browsing.
        private OverlayDesignInfo PreferredTileOverlayProfile => HasActiveDesign
            ? SavedDesigns.FirstOrDefault(profile => profile.Id == _designService.ActiveProfileId)
            : SavedDesigns.FirstOrDefault(profile => profile.Id == _appConfiguration.LastOverlayDesignProfileId)
                ?? SavedDesigns.FirstOrDefault();

        public DelegateCommand OpenDesignerCommand { get; private set; }
        public DelegateCommand UseDesignCommand { get; private set; }
        public DelegateCommand UseClassicOverlayCommand { get; private set; }
        public DelegateCommand RefreshDesignsCommand { get; private set; }
        public DelegateCommand<OverlayDesignInfo> EditSavedDesignCommand { get; private set; }
        public DelegateCommand<OverlayDesignInfo> ShowSavedDesignCommand { get; private set; }
        public DelegateCommand<OverlayDesignInfo> DeleteSavedDesignCommand { get; private set; }
        public DelegateCommand ConfirmDeleteDesignCommand { get; private set; }
        public DelegateCommand CancelDeleteDesignCommand { get; private set; }

        public bool IsDeleteDesignDialogOpen
        {
            get => _isDeleteDesignDialogOpen;
            set
            {
                if (!SetProperty(ref _isDeleteDesignDialogOpen, value)) return;
                if (!value) _pendingDesignDeletion = null;
                RaisePropertyChanged(nameof(DeleteDesignMessage));
                RaisePropertyChanged(nameof(IsDeletingActiveDesign));
                RaiseOverlayModeToggleProperties();
                UpdateSavedDesignCommands();
            }
        }

        public string DeleteDesignMessage => CxLang.Format("OverlayDesigns_DeleteMessage", _pendingDesignDeletion?.Name ?? string.Empty);
        public bool IsDeletingActiveDesign => _pendingDesignDeletion != null
            && _pendingDesignDeletion.Id == _designService?.ActiveProfileId;

        private void InitializeDesigns(IOverlayDesignService service, IEventAggregator events)
        {
            _designService = service;
            OpenDesignerCommand = new DelegateCommand(() =>
                events?.GetEvent<PubSubEvent<ViewMessages.OpenOverlayDesigner>>()
                    .Publish(new ViewMessages.OpenOverlayDesigner()), () => events != null);
            UseDesignCommand = new DelegateCommand(() => UseSelectedDesign(showOverlay: true),
                () => CanUseDesign && SelectedDesign != null);
            UseClassicOverlayCommand = new DelegateCommand(() => RunDesignAction(() =>
                _designService.Deactivate()), () => HasActiveDesign);
            RefreshDesignsCommand = new DelegateCommand(RefreshDesigns);
            EditSavedDesignCommand = new DelegateCommand<OverlayDesignInfo>(profile =>
            {
                if (!EditSavedDesignCommand.CanExecute(profile)) return;
                SelectedDesign = FindSavedDesign(profile);
                events.GetEvent<PubSubEvent<ViewMessages.OpenOverlayDesigner>>()
                    .Publish(new ViewMessages.OpenOverlayDesigner { ProfileId = profile.Id });
            }, profile => events != null && IsTileOverlayAvailable && !IsDeleteDesignDialogOpen && FindSavedDesign(profile) != null);
            ShowSavedDesignCommand = new DelegateCommand<OverlayDesignInfo>(profile =>
            {
                if (!ShowSavedDesignCommand.CanExecute(profile)) return;
                SelectedDesign = FindSavedDesign(profile);
                RunDesignAction(() => _designService.Activate(profile.Id));
            }, profile => CanUseDesign && !IsDeleteDesignDialogOpen && FindSavedDesign(profile) != null);
            DeleteSavedDesignCommand = new DelegateCommand<OverlayDesignInfo>(profile =>
            {
                if (!DeleteSavedDesignCommand.CanExecute(profile)) return;
                // Capture the context-menu target before opening the dialog. Neither list
                // selection nor an intervening refresh may redirect the eventual deletion.
                _pendingDesignDeletion = FindSavedDesign(profile);
                SelectedDesign = _pendingDesignDeletion;
                IsDeleteDesignDialogOpen = true;
            }, profile => IsTileOverlayAvailable && !IsDeleteDesignDialogOpen && SavedDesigns.Count > 1 && FindSavedDesign(profile) != null);
            ConfirmDeleteDesignCommand = new DelegateCommand(() =>
            {
                if (!ConfirmDeleteDesignCommand.CanExecute()) return;
                string profileId = _pendingDesignDeletion.Id;
                IsDeleteDesignDialogOpen = false;
                RunDesignAction(() => _designService.Delete(profileId));
            }, () => IsTileOverlayAvailable && IsDeleteDesignDialogOpen && SavedDesigns.Count > 1 && FindSavedDesign(_pendingDesignDeletion) != null);
            CancelDeleteDesignCommand = new DelegateCommand(() => IsDeleteDesignDialogOpen = false);
            if (service != null)
                service.Changed += OnDesignServiceChanged;
            UpdateDesignSelection();
        }

        private void UseSelectedDesign(bool showOverlay)
        {
            if (CanUseDesign && SelectedDesign != null)
                RunDesignAction(() => _designService.Activate(SelectedDesign.Id, showOverlay));
        }

        private void OnDesignServiceChanged(object sender, EventArgs e)
        {
            void Update()
            {
                if (_designStatusLanguage == CxLang.Instance.UiLanguage) _designActionError = null;
                _designStatusLanguage = CxLang.Instance.UiLanguage;
                UpdateDesignSelection();
            }
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
                Update();
            else
                _ = dispatcher.BeginInvoke(new Action(Update));
        }

        private void UpdateDesignSelection()
        {
            string previous = SelectedDesign?.Id;
            RaisePropertyChanged(nameof(SavedDesigns));
            SelectedDesign = SavedDesigns.FirstOrDefault(profile => profile.Id == previous)
                ?? SavedDesigns.FirstOrDefault(profile => profile.Id == _designService?.ActiveProfileId)
                ?? SavedDesigns.FirstOrDefault(profile => profile.Id == _appConfiguration.LastOverlayDesignProfileId)
                ?? SavedDesigns.FirstOrDefault();
            RaisePropertyChanged(nameof(DesignStatus));
            RaisePropertyChanged(nameof(ShowDesignStatus));
            RaisePropertyChanged(nameof(IsOverlayActive));
            RaisePropertyChanged(nameof(HasActiveDesign));
            RaisePropertyChanged(nameof(HasSavedDesigns));
            UpdateTileOverlayAvailability();
            RaisePropertyChanged(nameof(CanUseDesign));
            UseDesignCommand?.RaiseCanExecuteChanged();
            UseClassicOverlayCommand?.RaiseCanExecuteChanged();
            RaisePropertyChanged(nameof(IsDeletingActiveDesign));
        }

        private OverlayDesignInfo FindSavedDesign(OverlayDesignInfo profile) => profile == null ? null
            : SavedDesigns.FirstOrDefault(saved => saved.Id == profile.Id);

        private void UpdateSavedDesignCommands()
        {
            EditSavedDesignCommand?.RaiseCanExecuteChanged();
            ShowSavedDesignCommand?.RaiseCanExecuteChanged();
            DeleteSavedDesignCommand?.RaiseCanExecuteChanged();
            ConfirmDeleteDesignCommand?.RaiseCanExecuteChanged();
        }

        private void UpdateTileOverlayAvailability()
        {
            // Follow the active mode before hiding its old editor. General OSD options
            // remain selected when a mode or renderer changes in the background.
            if (SelectedOverlayTabIndex == 0 || SelectedOverlayTabIndex == 1)
                SelectedOverlayTabIndex = IsTileOverlayTabVisible ? 1 : 0;
            if (!IsTileOverlayTabVisible) IsDeleteDesignDialogOpen = false;
            RaisePropertyChanged(nameof(IsTileOverlayAvailable));
            RaisePropertyChanged(nameof(IsTileOverlayTabVisible));
            RaisePropertyChanged(nameof(ShownDesignId));
            RaisePropertyChanged(nameof(ShowDesignRecoveryActions));
            RaiseOverlayModeToggleProperties();
            UpdateSavedDesignCommands();
        }

        private void RaiseOverlayModeToggleProperties()
        {
            RaisePropertyChanged(nameof(IsTileOverlayEnabled));
            RaisePropertyChanged(nameof(CanToggleOverlayMode));
        }

        private void RefreshDesigns()
        {
            if (_designService != null)
                RunDesignAction(_designService.RefreshProfiles);
        }

        private void RunDesignAction(Action action)
        {
            try
            {
                _designActionError = null;
                action();
            }
            catch (Exception error) when (error is System.IO.IOException || error is System.IO.InvalidDataException
                || error is UnauthorizedAccessException || error is KeyNotFoundException
                || error is InvalidOperationException || error is ArgumentException || error is FormatException
                || error is NotSupportedException)
            {
                _designActionError = error;
            }
            UpdateDesignSelection();
        }
    }
}
