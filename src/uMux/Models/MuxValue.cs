namespace uMux.Models;

public class MuxValue
{
    public Guid? JobId { get; set; }
    public string? Sha256 { get; set; }
    public bool Failed { get; set; }
    public string? Src { get; set; }
    public string? MuxAssetId { get; set; }
    public string? PlaybackId { get; set; }
}
