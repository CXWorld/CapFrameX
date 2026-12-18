using CapFrameX.Contracts.Localization;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using Prism.Commands;
using Prism.Mvvm;

namespace CapFrameX.ViewModel.SubModels
{
    public sealed class ExtendedOsdLoggingViewModel : BindableBase
    {
        private readonly ExtendedOsdLoggingController _controller;
        private bool _isEnabled = false;
        private bool _isUpdating;
        private string _error = string.Empty;

        internal ExtendedOsdLoggingViewModel(ExtendedOsdLoggingController controller)
        {
            _controller = controller ?? throw new ArgumentNullException(nameof(controller));
            OpenLogFolderCommand = new DelegateCommand(OnOpenLogFolder);
            try
            {
                _isEnabled = _controller.IsEnabled();
            }
            catch (Exception ex)
            {
                _error = CxLang.Format("ExtendedOsdLoggingViewModel_CouldNotBeRead0", ex.Message);
                Trace.TraceError("Failed to read extended OSD logging state: {0}", ex);
            }
        }

        public ICommand OpenLogFolderCommand { get; }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (IsUpdating || (_isEnabled == value && !HasError))
                    return;

                _ = UpdateAsync(value);
            }
        }

        public bool IsUpdating
        {
            get => _isUpdating;
            private set => SetProperty(ref _isUpdating, value);
        }

        public string Error
        {
            get => _error;
            private set
            {
                if (SetProperty(ref _error, value))
                    RaisePropertyChanged(nameof(HasError));
            }
        }

        public bool HasError => !string.IsNullOrWhiteSpace(_error);

        private void OnOpenLogFolder()
        {
            try
            {
                string logDirectory = Path.Combine(Path.GetTempPath(), "cfx-osd-logs");
                Directory.CreateDirectory(logDirectory);
                if (!FolderLauncher.Open(logDirectory))
                    Error = CxLang.Format("ExtendedOsdLoggingViewModel_FolderCouldNotBeOpened0", logDirectory);
            }
            catch (Exception ex)
            {
                Error = CxLang.Format("ExtendedOsdLoggingViewModel_FolderCouldNotBeOpened0", ex.Message);
                Trace.TraceError("Failed to open OSD log folder: {0}", ex);
            }
        }

        private async Task UpdateAsync(bool enabled)
        {
            bool previousValue = _isEnabled;
            IsUpdating = true;
            SetProperty(ref _isEnabled, enabled, nameof(IsEnabled));
            Error = string.Empty;

            try
            {
                // Registry/file writes and the Windows environment broadcast must not block WPF.
                // Await resumes on the UI context so completion/error notifications stay on it.
                await Task.Run(() => _controller.SetEnabled(enabled));
            }
            catch (Exception ex)
            {
                SetProperty(ref _isEnabled, previousValue, nameof(IsEnabled));
                Error = CxLang.Format("ExtendedOsdLoggingViewModel_CouldNotBeUpdated0", ex.Message);
                Trace.TraceError("Failed to update extended OSD logging: {0}", ex);
            }
            finally
            {
                IsUpdating = false;
            }
        }
    }
}
