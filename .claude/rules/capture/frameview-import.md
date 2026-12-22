---
paths:
  - "source/**/FrameViewSensor*.cs"
  - "source/**/RecordManager.cs"
  - "source/**/RecordManagerCacheTest.cs"
  - "source/**/PmdTimeSeriesResampler.cs"
---

# FrameView sensor import

FrameView logs carry hardware sensor columns and repeat the latest reading in every frame row (on an
RTX 5090 with a Core Ultra 9 285K: the GPU values about every 0.5 s, the CPU power about every 0.2 s).
`FrameViewSensorColumnMapper` (`CapFrameX.Data`) maps them by normalized header onto LibreHardwareMonitor
names ("GPU Core", "CPU Total", "CPU Package", "Charge Level", "Discharge Rate", ...);
`ConvertPresentDataLinesToSessionRun` puts them onto 250 ms cells from the first frame
(`RecordManager.EmbeddedSensorInterval`) with `PmdTimeSeriesResampler`, each measured in its middle,
and fills `BetweenMeasureTime` (the first interval is the gap to the first frame), which aggregation and
cut need for a time axis. A cell without a reading stays NaN: the mask uses the same spans as the
resampler's cells. PCAT is added ahead of the driver power (`IsMeasurement`), so `GpuPower` takes it
whatever the column order. Of several GPUs only the one with the highest mean load is named "GPU Core" and
"GPU Memory" (`SelectPrimaryGpu`), the others "GPU1 Core", ..., which the analysis does not read: on a
Ryzen with integrated graphics FrameView logs the iGPU as GPU0 and the card as GPU1. The
drain rate is negated into the positive "Discharge Rate". E-core and P-core power are imported but never
count as CPU power. A CSV without sensor columns (PresentMon, and every live capture, whose rows take the
same path) keeps the per-frame MeasureTime and no BetweenMeasureTime. Aggregated runs are chained by their
intervals like native captures, so each seam can move the next run by up to half an interval and a frame
against its frames. Tests: `FrameViewSensorColumnMapperTest`, `RecordManagerCacheTest`
(`ConvertPresentData_*`) and `Integration/FrameViewSensorImportTest`, which follows a complete log
through analysis, sensor tab, FPS/W, save, aggregation and cut, once per scenario (a derived class):
S.T.A.L.K.E.R. 2 on an RTX 5090 (`FrameViewSensorImportNvidiaTest`) and Mafia: The Old Country on an
RX 9070 XT beside the 9800X3D's iGPU (`FrameViewSensorImportAmdTest`). Its AMDPwr ("GPU Power") belongs
to the iGPU, not the card: 79 W at full load against 292 W GPU TBP in a native capture, and NA with the
iGPU off in the BIOS. The import keeps FrameView's values as reported.
