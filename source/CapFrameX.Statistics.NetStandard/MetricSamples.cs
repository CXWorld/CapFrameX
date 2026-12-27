using CapFrameX.Data.Session.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.Statistics.NetStandard
{
    /// <summary>
    /// What the metrics of one or more runs are computed from. The GPU and CPU active metrics and the
    /// frame rates per watt have samples of their own; the frame times give plausible but wrong values.
    /// </summary>
    public sealed class MetricSamples
    {
        public IList<double> Frametimes { get; init; } = [];

        public IList<double> Displaytimes { get; init; } = [];

        public IList<double> GpuActiveTimes { get; init; } = [];

        public IList<double> CpuActiveTimes { get; init; } = [];

        /// <summary>The sensor readings in watts; empty without a sensor.</summary>
        public IList<int> CpuPower { get; init; } = [];

        /// <inheritdoc cref="CpuPower"/>
        public IList<int> GpuPower { get; init; } = [];

        /// <param name="useTbpSim">Prefers the simulated board power of the GPU, where there is one.</param>
        public static MetricSamples From(IEnumerable<ISessionRun> runs, bool useTbpSim)
            => Concat(runs.Select(run => From(run, useTbpSim)).ToList());

        /// <summary>
        /// The samples of all sets. A kind of sample one of them lacks is left out: combined with the
        /// frame times of all, the rest would give a value that belongs to none of the sets.
        /// </summary>
        public static MetricSamples Concat(IReadOnlyCollection<MetricSamples> sets)
        {
            return new MetricSamples
            {
                Frametimes = Join(set => set.Frametimes),
                Displaytimes = Join(set => set.Displaytimes),
                GpuActiveTimes = JoinComplete(set => set.GpuActiveTimes),
                CpuActiveTimes = JoinComplete(set => set.CpuActiveTimes),
                CpuPower = JoinComplete(set => set.CpuPower),
                GpuPower = JoinComplete(set => set.GpuPower)
            };

            T[] Join<T>(Func<MetricSamples, IList<T>> select) => sets.SelectMany(select).ToArray();

            T[] JoinComplete<T>(Func<MetricSamples, IList<T>> select)
                => sets.All(set => select(set).Count > 0) ? Join(select) : [];
        }

        private static MetricSamples From(ISessionRun run, bool useTbpSim)
        {
            var capture = run.CaptureData;
            var sensors = run.SensorData2;
            var tbpSim = useTbpSim ? sensors?.GpuTBPSim : null;

            return new MetricSamples
            {
                Frametimes = capture.MsBetweenPresents ?? [],
                Displaytimes = capture.MsBetweenDisplayChange ?? [],
                GpuActiveTimes = Recorded(capture.GpuActive),
                CpuActiveTimes = Recorded(capture.CpuActive),
                CpuPower = sensors?.CpuPower ?? [],
                GpuPower = tbpSim is { Length: > 0 } ? tbpSim : sensors?.GpuPower ?? []
            };
        }

        // A capture without the column is loaded with zeros.
        private static double[] Recorded(double[] activeTimes)
            => activeTimes != null && activeTimes.Any(time => time > 0) ? activeTimes : [];
    }
}
