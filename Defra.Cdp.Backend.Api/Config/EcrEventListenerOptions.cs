namespace Defra.Cdp.Backend.Api.Config;

public class EcrEventListenerOptions
{
    public const string Prefix = "EcrEvents";

    public string QueueUrl { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public int WaitTimeSeconds { get; set; } = 15;
}