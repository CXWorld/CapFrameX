using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    /// <summary>
    /// Denuvo Anti-Cheat denied the module scan of The Finals (Discovery-d.exe) to an elevated
    /// CapFrameX on 2026-12-21: the policy blocked it with "module scan failed (5)", a transient
    /// reason, so the status read Unavailable and nothing drew. A denied scan while a known kernel
    /// anti-cheat's driver service runs is final now, and the hook-free overlay stands in.
    /// </summary>
    [TestClass]
    public class KernelAntiCheatDetectionTest
    {
        private const string Denuvo = "Denuvo Anti-Cheat";

        [TestMethod]
        public void GetKernelAntiCheatName_KnowsTheDriverServices()
        {
            Assert.AreEqual("Denuvo Anti-Cheat", HookTargetPolicy.GetKernelAntiCheatName(Denuvo));
            Assert.AreEqual("Denuvo Anti-Cheat", HookTargetPolicy.GetKernelAntiCheatName("denuvo anti-cheat"));
            Assert.AreEqual("BattlEye", HookTargetPolicy.GetKernelAntiCheatName("BEDaisy"));
            Assert.AreEqual("Easy Anti-Cheat", HookTargetPolicy.GetKernelAntiCheatName("EasyAntiCheat_EOSSys"));
            Assert.IsNull(HookTargetPolicy.GetKernelAntiCheatName("Denuvo Anti-Cheat Update Service"));
            Assert.IsNull(HookTargetPolicy.GetKernelAntiCheatName("atvi-randgrid_msstore"));
            Assert.IsNull(HookTargetPolicy.GetKernelAntiCheatName(null));
        }

        [TestMethod]
        public void GetKernelAntiCheatReason_ADeniedScanNeedsTheRunningDriver()
        {
            string reason = HookTargetPolicy.GetKernelAntiCheatReason(5, Denuvo);
            StringAssert.StartsWith(reason, HookTargetPolicy.KernelAntiCheatReasonPrefix);
            StringAssert.Contains(reason, "'Denuvo Anti-Cheat'");

            Assert.IsNull(HookTargetPolicy.GetKernelAntiCheatReason(5, null));
            Assert.IsNull(HookTargetPolicy.GetKernelAntiCheatReason(5, "SomeDriver"));
            Assert.IsNull(HookTargetPolicy.GetKernelAntiCheatReason(87, Denuvo));
        }

        [TestMethod]
        public void GetDeniedScanReason_PrefersRicochet()
        {
            string both = HookTargetPolicy.GetDeniedScanReason(5,
                new[] { Denuvo, "atvi-randgrid_msstore" });
            StringAssert.StartsWith(both, HookTargetPolicy.RicochetReasonPrefix);

            string denuvo = HookTargetPolicy.GetDeniedScanReason(5, new[] { "SomeDriver", Denuvo });
            StringAssert.StartsWith(denuvo, HookTargetPolicy.KernelAntiCheatReasonPrefix);

            Assert.IsNull(HookTargetPolicy.GetDeniedScanReason(5, new string[0]));
            Assert.IsNull(HookTargetPolicy.GetDeniedScanReason(5, null));
            Assert.IsNull(HookTargetPolicy.GetDeniedScanReason(87, new[] { Denuvo }));
        }

        [TestMethod]
        public void HookFreeFallback_ForAKernelAntiCheatThatDeniedTheScan()
        {
            string reason = HookTargetPolicy.GetKernelAntiCheatReason(5, Denuvo);
            Assert.IsTrue(HookTargetPolicy.RequestsHookFreeFallback(reason));
            Assert.IsFalse(HookTargetPolicy.IsTransientStartupFailure(reason));

            string unavailable = HookOverlayManager.GetInGameUnavailableReason(true, 26880, "DXGI", reason);
            Assert.IsTrue(HookOverlayManager.IsHookFreeFallback(unavailable, reason, "DXGI"));

            HookOverlayStatus shown = HookOverlayManager.CreateHookFreeFallbackStatus(
                26880, "DXGI", visible: true, unavailable);
            Assert.AreEqual(EHookOverlayStatus.Blocked, shown.State);
            StringAssert.Contains(shown.Detail, "Denuvo Anti-Cheat");
            StringAssert.Contains(shown.Detail, "the hook-free overlay is shown instead");
        }
    }
}
