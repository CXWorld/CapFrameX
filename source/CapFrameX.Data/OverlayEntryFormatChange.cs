
using CapFrameX.Contracts.Overlay;
using Prism.Mvvm;

namespace CapFrameX.Data
{
	public class OverlayEntryFormatChange : BindableBase, IOverlayEntryFormatChange
	{
		private bool _colorsSelected = true;
		// Copied from a value without limits, they would delete those of all others.
		private bool _limitsSelected;
		private bool _formatSelected = true;

		public bool Colors
		{
			get
			{
				return _colorsSelected;
			}
			set
			{
				_colorsSelected = value;
				RaisePropertyChanged();
			}
		}

		public bool Limits
		{
			get
			{
				return _limitsSelected;
			}
			set
			{
				_limitsSelected = value;
				RaisePropertyChanged();
			}
		}
		public bool Format
		{
			get
			{
				return _formatSelected;
			}
			set
			{
				_formatSelected = value;
				RaisePropertyChanged();
			}
		}

	}
}
