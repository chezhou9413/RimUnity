using System;
using System.IO;
using System.Linq;
using System.Text;

namespace RimUnity.Diagnostics;

internal sealed partial class LabSampler
{
    private const string CpuCaveats = "仅统计 RimUnity 主线程各阶段耗时与分配，不含渲染线程及 GPU。Inclusive 包含子阶段，请勿直接相加；Self 已扣除已插桩的子阶段。分位数为每帧累计值（含零调用帧），MaxCall 为单次调用峰值。阶段内可能包含宿主 API 与脚本回调。";

    private object CpuJson(LabCpuReport.Stage[] stages, LabCpuReport.BatchCounter[] reasons) => new
    {
        Enabled = cpu != null, Mode = cpu?.Mode.ToString() ?? "Off", StagesEnabled = cpu?.StagesEnabled == true,
        BridgeCaveats = "Main-thread CPU timing and allocation only (excludes GPU). GC counters are process-wide.", Frames = cpu?.FrameCount ?? 0,
        ClockFrequency = System.Diagnostics.Stopwatch.Frequency,
        InvalidScopes = cpu?.InvalidScopes ?? 0, CrossThreadScopesSkipped = cpu?.CrossThreadScopes ?? 0,
        SnapshotCoverage = SnapshotCoverage(), Families = FamilyStages(), Caveats = CpuCaveats, Stages = stages, BatchCounters = reasons, FrameWindows = LabCpuReport.Windows(cpu),
        TrailCpu = cpu?.Trails?.Snapshot(),
        FrameWindowCaveats = "Disjoint timeline windows partition complete FrameEnqueued intervals and overlap stage scopes (do not add them to stage times). Incomplete boundary frames are omitted.",
        FrameData = "*.stages.csv, *.batch.csv and *.windows.csv; keyed by frame in *.frames.csv"
    };

    private string CpuText(LabCpuReport.Stage[] stages, LabCpuReport.BatchCounter[] reasons)
    {
        var text = new StringBuilder("CPU 阶段测量：" + (cpu == null ? "关闭（不提供 Bridge 耗时）" : cpu.Mode.ToString()) + "\n");
        var coverage = SnapshotCoverage();
        if (coverage != null)
            text.AppendLine(FormattableString.Invariant($"快照覆盖：HDR {coverage.HdrCalls} 次 / {coverage.HdrCommands} 项；Bloom {coverage.BloomCalls} 次 / {coverage.BloomCommands} 项；Bloom 非空 {coverage.BloomNonemptyFrames}/{coverage.Frames} 帧；图层掩码 OR={coverage.BloomMask}。"));
        long mainBytes = 0, observerBytes = 0; double observerMs = 0;
        for (int i = 0; i < count; i++)
        { mainBytes += samples[i].MainThreadAllocatedBytes; observerBytes += samples[i].ObserverAllocatedBytes; observerMs += samples[i].ObserverCpuMs; }
        double coveredBytes = stages.Sum(s => s.SelfBytesPerFrame);
        text.AppendLine(FormattableString.Invariant($"主线程分配平均 {mainBytes / (double)Math.Max(1, count):F1} B/帧；Observer 平均 {observerMs / Math.Max(1, count):F6} ms / {observerBytes / (double)Math.Max(1, count):F1} B/帧"));
        if (cpu != null)
        {
            text.AppendLine(FormattableString.Invariant($"已覆盖阶段 Self 合计 {stages.Sum(s => s.MeanSelfMs):F6} ms/帧 / {coveredBytes:F1} B/帧；未覆盖主线程分配约 {Math.Max(0, mainBytes / (double)Math.Max(1, count) - coveredBytes):F1} B/帧"));
            text.AppendLine($"记录帧数 {cpu.FrameCount}；无效/未闭合 scope {cpu.InvalidScopes}；跳过非主线程 scope {cpu.CrossThreadScopes}");
            text.AppendLine("stage\tcalls\tcalls/frame\tmean_incl_ms\tmean_self_ms\tp95_incl_ms\tp99_incl_ms\tp95_self_ms\tp99_self_ms\tmax_frame_ms\tmax_call_ms\tincl_B/frame\tself_B/frame\tvertices\tindices");
            foreach (var s in stages.OrderByDescending(s => s.MeanSelfMs))
                text.AppendLine(FormattableString.Invariant($"{s.Name}\t{s.Calls}\t{s.CallsPerFrame:F3}\t{s.MeanInclusiveMs:F6}\t{s.MeanSelfMs:F6}\t{s.P95InclusiveMs:F6}\t{s.P99InclusiveMs:F6}\t{s.P95SelfMs:F6}\t{s.P99SelfMs:F6}\t{s.MaxFrameInclusiveMs:F6}\t{s.MaxCallMs:F6}\t{s.InclusiveBytesPerFrame:F1}\t{s.SelfBytesPerFrame:F1}\t{s.Vertices}\t{s.Indices}"));
            text.AppendLine("混合场景类型归属（与上方阶段重叠，不可再次相加；仅初始注册系统，包含子发射器；延迟 Flush 不归属类型）：family\tname\tstage\tcalls\tmean_incl_ms/frame\tmean_self_ms/frame\tself_B/frame\tmax_call_ms");
            foreach (var row in FamilyStages())
                text.AppendLine(FormattableString.Invariant($"{row.Family}\t{row.Name}\t{row.Stage}\t{row.Calls}\t{row.MeanInclusiveMs:F6}\t{row.MeanSelfMs:F6}\t{row.SelfBytesPerFrame:F1}\t{row.MaxCallMs:F6}"));
            text.AppendLine("合批诊断：reason\tcount\tper_frame");
            foreach (var r in reasons) text.AppendLine(FormattableString.Invariant($"{r.Name}\t{r.Count}\t{r.PerFrame:F3}"));
            text.AppendLine("主线程互斥时间窗口（与上述阶段重叠，不能再次相加）：window\tcomplete_frames\tmean_ms\tp95_ms\tmax_ms\tB/frame\tp99_ms\tstddev_ms\tgen0\tgen1\tgen2");
            foreach (var w in LabCpuReport.Windows(cpu))
                text.AppendLine(FormattableString.Invariant($"{w.Name}\t{w.CompleteFrames}\t{w.MeanMs:F6}\t{w.P95Ms:F6}\t{w.MaxMs:F6}\t{w.BytesPerFrame:F1}\t{w.P99Ms:F6}\t{w.StdDevMs:F6}\t{w.Gen0}\t{w.Gen1}\t{w.Gen2}"));
            text.AppendLine("注：EnqueueToPrePoll 含上一帧统计回调与等待；PrePollToBridge / BridgeToEnqueue 为桥接前后的宿主工作；Bridge 含测试场更新。缺失边界的帧已略过。");
        }
        text.AppendLine("注：GC 计数为进程级并在 Bridge 边界采样，StdDev 为有效帧窗口的总体标准差。");
        if (cpu?.Trails is { } trails)
        {
            var trail = trails.Snapshot();
            text.AppendLine($"拖尾系统级测量：有效帧 {trail.Frames}；异常帧 {trail.InvalidFrames}；未注册系统 scope {trail.UnknownSystemScopes}；非主线程 scope {trail.WrongThreadScopes}；旧/新几何调用 {trail.LegacyGeometryCalls}/{trail.CurrentGeometryCalls}");
            text.AppendLine("trail_stage\tcalls/frame\tmean_ms\tp95_ms\tp99_ms\tmax_ms\tB/frame");
            foreach (var row in trail.Stages)
                text.AppendLine(FormattableString.Invariant($"{row.Stage}\t{row.CallsPerFrame:F3}\t{row.MeanMs:F6}\t{row.P95Ms:F6}\t{row.P99Ms:F6}\t{row.MaxMs:F6}\t{row.BytesPerFrame:F1}"));
            text.AppendLine("system_slot\tinstance_id\tgeometry_ms/frame\tsubmit_ms/frame\tgeometry_calls/frame\tsubmit_calls/frame");
            foreach (var row in trail.Systems)
                text.AppendLine(FormattableString.Invariant($"{row.Slot}\t{row.InstanceId}\t{row.Geometry.MeanMs:F6}\t{row.Submit.MeanMs:F6}\t{row.Geometry.CallsPerFrame:F3}\t{row.Submit.CallsPerFrame:F3}"));
            text.AppendLine(trail.Caveats);
        }
        return text.AppendLine(CpuCaveats).ToString();
    }

    // Long-form numeric rows avoid enormous repeated JSON objects. Export is outside sampling.
    private sealed record Coverage(int Frames, long HdrCalls, long HdrCommands, long BloomCalls, long BloomCommands, int BloomNonemptyFrames, int BloomMask);
    private sealed record FamilyStage(int Family, string Name, string Stage, long Calls, double MeanInclusiveMs, double MeanSelfMs, double SelfBytesPerFrame, double MaxCallMs);
    private FamilyStage[] FamilyStages()
    {
        if (cpu?.StagesEnabled != true) return Array.Empty<FamilyStage>();
        var result = new System.Collections.Generic.List<FamilyStage>();
        foreach (int family in Enumerable.Range(0, LabCpuMetrics.FamilyCount))
            foreach (var stage in new[] { LabCpuStage.ParticleRenderer, LabCpuStage.ParticleGeometry, LabCpuStage.TrailGeometry,
                LabCpuStage.ParticleAttributes, LabCpuStage.ParticleSort, LabCpuStage.SimulationSystemStep })
            {
                var metric = cpu.Family(family, stage);
                if (metric.Calls == 0) continue;
                double frames = Math.Max(1, cpu.FrameCount);
                result.Add(new(family, LabStressScenario.Names[family], stage.ToString(), metric.Calls,
                    LabCpuReport.Ms(metric.Ticks) / frames, LabCpuReport.Ms(metric.SelfTicks) / frames,
                    metric.SelfBytes / frames, LabCpuReport.Ms(metric.MaxCallTicks)));
            }
        return result.ToArray();
    }
    private Coverage SnapshotCoverage()
    {
        if (cpu?.StagesEnabled != true) return null;
        long hdr = 0, commands = 0, bloom = 0, bloomCommands = 0; int nonempty = 0, mask = 0;
        for (int f = 0; f < cpu.FrameCount; f++)
        {
            var value = cpu.GetSnapshot(f); hdr += value.HdrCalls; commands += value.HdrCommands;
            bloom += value.BloomCalls; bloomCommands += value.BloomCommands; mask |= value.BloomMask;
            if (value.BloomCommands > 0) nonempty++;
        }
        return new(cpu.FrameCount, hdr, commands, bloom, bloomCommands, nonempty, mask);
    }

    private void WriteCpuFrames(string prefix, Encoding encoding)
    {
        if (cpu == null) return;
        WriteWindowFrames(prefix, encoding);
        if (!cpu.StagesEnabled) return;
        using (var families = new StreamWriter(prefix + ".families.csv", false, encoding))
        {
            families.WriteLine("family,name,stage,calls,mean_inclusive_ms_per_frame,mean_self_ms_per_frame,self_bytes_per_frame,max_call_ms");
            foreach (var row in FamilyStages())
                families.WriteLine(FormattableString.Invariant($"{row.Family},{row.Name},{row.Stage},{row.Calls},{row.MeanInclusiveMs:F6},{row.MeanSelfMs:F6},{row.SelfBytesPerFrame:F1},{row.MaxCallMs:F6}"));
        }
        using var stages = new StreamWriter(prefix + ".stages.csv", false, encoding);
        using var batch = new StreamWriter(prefix + ".batch.csv", false, encoding);
        using var snapshots = new StreamWriter(prefix + ".snapshots.csv", false, encoding);
        snapshots.WriteLine("frame,hdr_calls,hdr_commands,bloom_calls,bloom_commands,bloom_mask");
        stages.WriteLine("frame,stage,calls,inclusive_ms,self_ms,inclusive_bytes,self_bytes,max_call_ms,vertices,indices");
        batch.WriteLine("frame,reason,count");
        for (int f = 0; f < cpu.FrameCount; f++)
        {
            var capture = cpu.GetSnapshot(f);
            snapshots.WriteLine(FormattableString.Invariant($"{f + 1},{capture.HdrCalls},{capture.HdrCommands},{capture.BloomCalls},{capture.BloomCommands},{capture.BloomMask}"));
            for (int s = 0; s < LabCpuMetrics.StageCount; s++)
            {
                var m = cpu.Get(f, (LabCpuStage)s);
                if (m.Calls == 0 && m.Vertices == 0 && m.Indices == 0) continue;
                stages.WriteLine(FormattableString.Invariant($"{f + 1},{(LabCpuStage)s},{m.Calls},{LabCpuReport.Ms(m.Ticks):F6},{LabCpuReport.Ms(m.SelfTicks):F6},{m.Bytes},{m.SelfBytes},{LabCpuReport.Ms(m.MaxCallTicks):F6},{m.Vertices},{m.Indices}"));
            }
            for (int r = 0; r < LabCpuMetrics.ReasonCount; r++)
            {
                long value = cpu.Reason(f, (LabBatchReason)r);
                if (value != 0) batch.WriteLine(FormattableString.Invariant($"{f + 1},{(LabBatchReason)r},{value}"));
            }

        }
    }

    private void WriteWindowFrames(string prefix, Encoding encoding)
    {
        using var windows = new StreamWriter(prefix + ".windows.csv", false, encoding);
        windows.WriteLine("frame,window,elapsed_ms,main_thread_allocated_bytes,gc_counters_available,gen0,gen1,gen2");
        for (int f = 0; f < cpu.FrameCount; f++) if (cpu.HasWindows(f))
            for (int w = 0; w < (int)LabFrameWindow.Count; w++)
            {
                var value = cpu.GetWindow(f, (LabFrameWindow)w);
                windows.WriteLine(FormattableString.Invariant($"{f + 1},{(LabFrameWindow)w},{LabCpuReport.Ms(value.Ticks):F6},{value.Bytes},{w == (int)LabFrameWindow.Bridge},{value.Gen0},{value.Gen1},{value.Gen2}"));
            }
    }
}
