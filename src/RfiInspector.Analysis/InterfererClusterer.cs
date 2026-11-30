namespace RfiInspector.Analysis;

/// <summary>
/// Clusters active tracks by audio-Hz offset and rough SNR signature so one source is not double-counted.
/// </summary>
public static class InterfererClusterer
{
    public static int Count(IReadOnlyList<SignalTrack> tracks, DetectionConfig config)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(config);

        var active = tracks.Where(t => t.IsActive).OrderBy(t => t.FrequencyHz).ToList();
        if (active.Count == 0)
        {
            return 0;
        }

        var clusters = new List<Cluster>();
        foreach (var track in active)
        {
            Cluster? match = null;
            double bestDistance = double.MaxValue;
            foreach (var cluster in clusters)
            {
                double hzDistance = Math.Abs(track.FrequencyHz - cluster.CentroidHz);
                float snrDistance = Math.Abs(track.SnrDb - cluster.MeanSnrDb);
                if (hzDistance <= config.InterfererClusterHz
                    && snrDistance <= config.SignatureSnrToleranceDb
                    && hzDistance < bestDistance)
                {
                    bestDistance = hzDistance;
                    match = cluster;
                }
            }

            if (match is null)
            {
                clusters.Add(new Cluster(track.FrequencyHz, track.SnrDb));
            }
            else
            {
                match.Absorb(track.FrequencyHz, track.SnrDb);
            }
        }

        return clusters.Count;
    }

    private sealed class Cluster
    {
        private int _count;

        public Cluster(double hz, float snrDb)
        {
            CentroidHz = hz;
            MeanSnrDb = snrDb;
            _count = 1;
        }

        public double CentroidHz { get; private set; }

        public float MeanSnrDb { get; private set; }

        public void Absorb(double hz, float snrDb)
        {
            _count++;
            CentroidHz += (hz - CentroidHz) / _count;
            MeanSnrDb += (snrDb - MeanSnrDb) / _count;
        }
    }
}
