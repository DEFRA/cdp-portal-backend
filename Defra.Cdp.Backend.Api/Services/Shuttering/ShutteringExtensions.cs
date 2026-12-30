namespace Defra.Cdp.Backend.Api.Services.Shuttering;

public static class ShutteringExtensions
{
    public static void AddShuttering(this IServiceCollection service)
    {
        service.AddSingleton<IShutteringService, ShutteringService>();
        service.AddSingleton<IShutteringArchiveService, ShutteringArchiveService>();
    }
}
