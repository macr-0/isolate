namespace Isolate.Models;

public readonly record struct EncoderProgress(
    string SourcePath,
    long   TotalSamples,
    long   SamplesWritten,
    double Percent)
{
    public static EncoderProgress Create(string sourcePath, long total, long written)
    {
        var pct = total <= 0 ? 0.0 : (double)written / total * 100.0;
        return new EncoderProgress(sourcePath, total, written, pct);
    }
}
