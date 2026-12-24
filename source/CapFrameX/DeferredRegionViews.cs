using System;
using System.Collections.Generic;
using System.Linq;
using Prism.Navigation.Regions;

namespace CapFrameX
{
    /// <summary>
    /// Adds the views of a region one per idle turn. A tab clicked before its view exists cannot
    /// be opened by the region; its view then comes next and is opened as soon as it is there.
    /// </summary>
    public sealed class DeferredRegionViews
    {
        private readonly IRegion _region;
        private readonly List<Type> _remaining;
        private readonly Action<Type> _register;
        private readonly Action<Action> _whenIdle;
        private readonly Action _drained;
        private string _requestedView;

        public DeferredRegionViews(IRegion region, IEnumerable<Type> viewTypes, Action<Type> register,
            Action<Action> whenIdle, Action drained)
        {
            _region = region;
            _remaining = viewTypes.ToList();
            _register = register;
            _whenIdle = whenIdle;
            _drained = drained;
        }

        public void Start()
        {
            _region.NavigationService.NavigationFailed += OnNavigationFailed;
            _region.NavigationService.Navigated += OnNavigated;
            _whenIdle(RegisterNext);
        }

        private void RegisterNext()
        {
            if (_remaining.Count == 0)
            {
                _region.NavigationService.NavigationFailed -= OnNavigationFailed;
                _region.NavigationService.Navigated -= OnNavigated;
                _drained();
                return;
            }

            var viewType = _remaining.Find(type => type.Name == _requestedView) ?? _remaining[0];
            _remaining.Remove(viewType);
            try
            {
                _register(viewType);
                if (viewType.Name == _requestedView)
                {
                    _requestedView = null;
                    _region.RequestNavigate(viewType.Name);
                }
            }
            finally
            {
                _whenIdle(RegisterNext);
            }
        }

        private void OnNavigationFailed(object sender, RegionNavigationFailedEventArgs e)
        {
            string view = e.Uri.OriginalString;
            _requestedView = _remaining.Any(type => type.Name == view) ? view : null;
        }

        // Another tab was opened in the meantime.
        private void OnNavigated(object sender, RegionNavigationEventArgs e) => _requestedView = null;
    }
}
