---
paths:
  - "source/CapFrameX.SystemInfo.NetStandard/**"
  - "source/CapFrameX.Contracts/Data/EResizableBarStatus.cs"
  - "source/CapFrameX.Contracts/Sensor/SelectedGpu.cs"
  - "source/CapFrameX.ViewModel/StateViewModelSystemStatus.cs"
  - "source/CapFrameX.Test/Sensor/ResizableBarEvaluationTest.cs"
---

# Resizable BAR status

`SystemInfo` asks three probes of Mixaill.HwInfo: the PCI memory ranges (setup API), Direct3D (KMT
memory segments) and Vulkan (memory types). `ResizableBarEvaluation.Evaluate` turns them into
`ISystemInfo.ResizableBarStatus`, the only status to show, save or report. The status bar, the Info
page with its copied report, the capture files and `cfx_get_current_system` read it; the readings of
the probes are details for the tooltip and the MCP tool.

- **It follows the adapter selected in the settings**, like the GPU name and sensors:
  `ISensorService.GetSelectedGpu` applies the same selection ("Auto": the card first), and the PCI
  vendor and device ID (`GenericGpu.PciDeviceId`) picks its readings. Two cards of one model share the
  ID and count together. Until the sensor service is ready, every card counts: it holds its lock while
  it opens the hardware. `StateViewModel` refreshes the status then and on every switch.
- **Integrated GPUs have none**, `NotApplicable`. Their memory is the system memory, so the probes
  contradict each other. Arc B390 (Core Ultra X7 358H, driver 32.0.101.9261, 2026-12-27): PCI BAR
  256 MiB, Direct3D 0, Vulkan 18394 MiB. Vulkan calls the whole shared heap device-local and
  host-visible, and the Direct3D reading only counts segments up to the dedicated memory (128 MiB
  there), so it can never pass the limit of 256 MiB. Until 1.9.4 this read "Partial", in captures
  "Disabled", and one GPU was enough for "on", whichever was selected.
- **What counts as integrated.** The device type of Vulkan. For a GPU Vulkan does not list, the
  Direct3D flag `HybridIntegrated` (set by the driver, documented in one line) or the type from the
  sensor library decides. Software renderers and virtual displays are left out.
- **The rule for a card.** PCI without a large range: `Disabled`. Otherwise Direct3D and Vulkan
  decide, `Partial` when they disagree; a missing reading has no say.
- **The status bar always shows it**, "Unknown" without a reading; only the tooltip needs details.
- **Capture files** say `Enabled`, `Partial`, `Disabled` or `Not applicable`, in English in every
  language; an unknown status stays empty.

Not checked on a device: a PC with an integrated GPU and a card, and switching between them.
