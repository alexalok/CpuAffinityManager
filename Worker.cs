using System.ComponentModel;
using System.Diagnostics;

namespace CpuAffinityManager;

public class Worker(ILogger<Worker> _logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogDebug("Worker running at: {time}", DateTimeOffset.Now);
            try
            {
                ExecuteIteration();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception during iteration");
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }

    void ExecuteIteration()
    {
        var processes = Process.GetProcesses();

        var processorCount = Environment.ProcessorCount;
        _logger.LogDebug("{ProcessorCount} cores are available", processorCount);

        int halfAffinity = (1 << (processorCount / 2)) - 1;
        _logger.LogDebug("Half affinity: 0x{HalfAffinity:X}", halfAffinity);

        int allAffinity = (1 << processorCount) - 1;
        _logger.LogDebug("allAffinity: 0x{allAffinity:X}", allAffinity);

        int overwatchAffinity = allAffinity ^ halfAffinity;
        _logger.LogDebug("overwatchAffinity: 0x{overwatchAffinity:X}", overwatchAffinity);

        var nonOverwatchAffinity = ~overwatchAffinity & allAffinity;
        Debug.Assert(nonOverwatchAffinity == halfAffinity);
        _logger.LogDebug("nonOverwatchAffinity: 0x{nonOverwatchAffinity:X}", nonOverwatchAffinity);

        var isOverwatchRunning = Process.GetProcessesByName("Overwatch").Any();
        int succeeded = 0;
        int failed = 0;
        foreach (var process in processes)
        {
            try
            {
                bool isOverwatch = process.ProcessName == "Overwatch";
                if (isOverwatch)
                {
                    if (process.ProcessorAffinity != allAffinity
                        && process.ProcessorAffinity != overwatchAffinity)
                        continue; // ow has externally changed affinity

                    process.ProcessorAffinity = overwatchAffinity;
                }
                else
                {
                    if (process.ProcessorAffinity != allAffinity
                        && process.ProcessorAffinity != halfAffinity)
                        continue; // non-ow process has externally changed affinity

                    process.ProcessorAffinity = isOverwatchRunning ? nonOverwatchAffinity : allAffinity;
                }

                succeeded++;
            }
            catch (Win32Exception)
            {
                // access denied
                failed++;
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // has already exited
                failed++;
            }
        }
        _logger.LogDebug("Updated {Succeeded} processes, failed {Failed}", succeeded, failed);
    }
}
