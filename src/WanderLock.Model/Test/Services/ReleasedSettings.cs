namespace WanderLock.Test.Services;

/// <summary>
/// The settings file of every release, written by that release's own code, with made-up devices and most settings changed.
/// Each release adds its own (DES-18). Never change one: users have files like these.
/// </summary>
internal static class ReleasedSettings
{
    public const string V0_1_0 = /*lang=json,strict*/ """
        {
          "BackRssiThreshold": -65,
          "AwayRssiThreshold": -85,
          "AwayAfter": 30000,
          "SignalTimeout": 120000,
          "LockOnSignalLoss": true,
          "PreventLockWhileInUse": true,
          "InUseFor": 30000,
          "BackDeviceRule": 1,
          "AwayDeviceRule": 1,
          "LockWhenAway": true,
          "TurnOffDisplayWhenAway": true,
          "UnlockWhenBack": false,
          "WakeDisplayWhenBack": false,
          "OtherLockUnlock": 3,
          "UnlockWithDevicesFollowedByName": false,
          "MinimumRssi": null,
          "PauseMediaWhileLocked": true,
          "NotifyOnLock": false,
          "CheckForUpdatesAutomatically": true,
          "LogDetail": 2,
          "LastUpdateCheck": "2026-12-31T09:30:00+01:00",
          "PendingUpdate": {
            "Version": "v9.9.9",
            "DownloadUrl": null,
            "ReleaseUrl": "https://github.com/sean-skelly/WanderLock/releases/tag/v9.9.9",
            "ImportantBefore": "1.2.1"
          },
          "MonitoredDevices": [
            "11111111-2222-3333-4444-555555555555",
            "be522239-973b-7661-ae5f-05cfd2f176ee"
          ],
          "FollowedDevices": [
            {
              "Name": "MyPhone",
              "CompanyId": 76,
              "Model": "iPhone19,3"
            }
          ]
        }
        """;

    public const string V0_2_0 = /*lang=json,strict*/ """
        {
          "BackRssiThreshold": -65,
          "AwayRssiThreshold": -85,
          "AwayAfter": 30000,
          "SignalTimeout": 120000,
          "LockOnSignalLoss": true,
          "PreventLockWhileInUse": true,
          "InUseFor": 30000,
          "BackDeviceRule": 1,
          "AwayDeviceRule": 1,
          "LockWhenAway": true,
          "TurnOffDisplayWhenAway": true,
          "UnlockWhenBack": false,
          "WakeDisplayWhenBack": false,
          "OtherLockUnlock": 3,
          "UnlockWithDevicesFollowedByName": false,
          "MinimumRssi": null,
          "PauseMediaWhileLocked": true,
          "NotifyOnLock": false,
          "CheckForUpdatesAutomatically": true,
          "LogDetail": 2,
          "LastUpdateCheck": "2026-12-31T09:30:00+01:00",
          "PendingUpdate": {
            "Version": "v9.9.9",
            "DownloadUrl": null,
            "ReleaseUrl": "https://github.com/sean-skelly/WanderLock/releases/tag/v9.9.9",
            "ImportantBefore": "1.2.1"
          },
          "AnnouncedUnlockSupport": "",
          "MonitoredDevices": [
            "11111111-2222-3333-4444-555555555555",
            "be522239-973b-7661-ae5f-05cfd2f176ee"
          ],
          "FollowedDevices": [
            {
              "Name": "MyPhone",
              "CompanyId": 76,
              "Model": "iPhone19,3"
            }
          ]
        }
        """;

    /// <summary>A made-up file of a later version, in the format that this version knows, with things it doesn't know.</summary>
    public const string Future = /*lang=json,strict*/ """
        {
          "Format": 1,
          "SavedBy": "9.0.0",
          "BackRssiThreshold": -65,
          "AwayRssiThreshold": -85,
          "QuietHours": { "From": "22:00", "To": "07:00", "Days": [1, 2, 3] },
          "AwayDeviceRule": 7,
          "OtherLockUnlock": 9,
          "LogDetail": "Everything",
          "UnlockWhenBack": true,
          "MonitoredDevices": ["11111111-2222-3333-4444-555555555555", { "Kind": "Watch" }],
          "FollowedDevices": [
            { "Name": "MyPhone", "CompanyId": 76, "Model": "iPhone19,3", "Color": "blue" },
            { "Key": "made-up" }
          ],
          "Precision": 1.50
        }
        """;
}
