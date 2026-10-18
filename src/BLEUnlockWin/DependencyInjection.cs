using BLEUnlockWin.Model.Services;
using Microsoft.Extensions.DependencyInjection;

namespace BLEUnlockWin;

/// <summary>
/// Static service registration for DI container
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Build a service provider with all required services registered
    /// </summary>
    public static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton<BleService, BleService>();
        services.AddSingleton<NotificationService, NotificationService>();

        return services.BuildServiceProvider();
    }
}
