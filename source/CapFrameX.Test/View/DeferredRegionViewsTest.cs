using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Prism.Container.DryIoc;
using Prism.Ioc;
using Prism.Navigation.Regions;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The tabs are built one by one after the window appeared. A tab clicked before its turn was
    /// marked as selected while the page of the Info tab stayed.
    /// </summary>
    [STATestClass]
    public class DeferredRegionViewsTest
    {
        private readonly Queue<Action> _idle = new();
        private readonly List<Type> _registered = [];
        private IRegion _region;

        [TestInitialize]
        public void Initialize()
        {
            var container = new DryIocContainerExtension();
            _region = new SingleActiveRegion { Name = "DataRegion" };
            _region.NavigationService = new RegionNavigationService(container,
                new RegionNavigationContentLoader(container), new RegionNavigationJournal()) { Region = _region };
            _region.Add(new StartView());
            _region.Activate(_region.Views.Single());
            new DeferredRegionViews(_region, [typeof(FirstView), typeof(SecondView), typeof(ThirdView)],
                Register, _idle.Enqueue, () => { }).Start();
        }

        [TestMethod]
        public void ViewsAreAddedInOrderAndStayInTheBackground()
        {
            RunIdle();

            CollectionAssert.AreEqual(new[] { typeof(FirstView), typeof(SecondView), typeof(ThirdView) }, _registered);
            Assert.IsInstanceOfType<StartView>(_region.ActiveViews.Single());
        }

        [TestMethod]
        public void AViewRequestedBeforeItExistsComesNextAndIsOpened()
        {
            _region.RequestNavigate(nameof(ThirdView));

            _idle.Dequeue()();

            Assert.IsInstanceOfType<ThirdView>(_region.ActiveViews.Single());
            RunIdle();
            CollectionAssert.AreEqual(new[] { typeof(ThirdView), typeof(FirstView), typeof(SecondView) }, _registered);
            Assert.IsInstanceOfType<ThirdView>(_region.ActiveViews.Single());
        }

        [TestMethod]
        public void TheLastRequestWins()
        {
            _region.RequestNavigate(nameof(ThirdView));
            _region.RequestNavigate(nameof(SecondView));

            RunIdle();

            Assert.IsInstanceOfType<SecondView>(_region.ActiveViews.Single());
        }

        [TestMethod]
        public void ReturningToAnOpenTabCancelsTheRequest()
        {
            _region.RequestNavigate(nameof(ThirdView));
            _region.RequestNavigate(nameof(StartView));

            RunIdle();

            Assert.IsInstanceOfType<StartView>(_region.ActiveViews.Single());
        }

        private void Register(Type viewType)
        {
            _registered.Add(viewType);
            _region.Add(Activator.CreateInstance(viewType));
        }

        private void RunIdle()
        {
            while (_idle.TryDequeue(out var action)) action();
        }

        private sealed class StartView : UserControl;
        private sealed class FirstView : UserControl;
        private sealed class SecondView : UserControl;
        private sealed class ThirdView : UserControl;
    }
}
