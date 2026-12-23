using System.Runtime.Versioning;

namespace DevOpsDeck.App.Shared.Notifications.Windows;

/// <summary>
/// <see cref="IToastPlatform"/> on Windows: <c>Windows.UI.Notifications</c> through <see cref="WinRt"/>. Every object a
/// call creates is released in the same call; nothing is kept between calls, so the app holds no WinRT object while it
/// shows no toast. Calls come from the UI thread (an apartment already); <see cref="WinRt.EnsureApartment"/> covers any
/// other caller.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
public sealed class WindowsToasts(ToastIdentity identity) : IToastPlatform
{
    private const string Manager = "Windows.UI.Notifications.ToastNotificationManager";

    public void Show(string xml, string tag, string group, DateTimeOffset expiresAt, bool suppressPopup)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(group);
        WinRt.EnsureApartment();
        nint document = 0, documentIO = 0, factory = 0, toast = 0, toast2 = 0, expiry = 0, notifier = 0;
        try
        {
            // The toast's content: an XmlDocument loaded from the text ToastContent built (Windows parses it, so a malformed
            // document fails here, before anything shows).
            document = WinRt.ActivateInstance("Windows.Data.Xml.Dom.XmlDocument");
            documentIO = WinRt.QueryInterface(document, WinRt.IidXmlDocumentIO, "IXmlDocumentIO");
            using (var text = new WinRt.HString(xml))
            {
                WinRt.CallIn(documentIO, 6, text.Handle, "IXmlDocumentIO.LoadXml");
            }

            // ToastNotificationFactory.CreateToastNotification(XmlDocument): the factory wants the IXmlDocument interface.
            var xmlDocument = WinRt.QueryInterface(document, WinRt.IidXmlDocument, "IXmlDocument");
            try
            {
                factory = WinRt.Factory("Windows.UI.Notifications.ToastNotification", WinRt.IidToastNotificationFactory);
                toast = WinRt.CallInOut(factory, 6, xmlDocument, "IToastNotificationFactory.CreateToastNotification");
            }
            finally
            {
                WinRt.Release(xmlDocument);
            }

            // ExpirationTime: when the notification centre drops it. It takes an IReference<DateTime>, made by
            // PropertyValue.CreateDateTime from the time in 100 ns units since 1601 (what DateTimeOffset.ToFileTime gives).
            expiry = DateTimeReference(expiresAt);
            WinRt.CallIn(toast, 7, expiry, "IToastNotification.put_ExpirationTime");

            // Tag and group (IToastNotification2): a toast with the same pair replaces the one in the notification centre.
            toast2 = WinRt.QueryInterface(toast, WinRt.IidToastNotification2, "IToastNotification2");
            using (var tagText = new WinRt.HString(tag))
            {
                WinRt.CallIn(toast2, 6, tagText.Handle, "IToastNotification2.put_Tag");
            }

            using (var groupText = new WinRt.HString(group))
            {
                WinRt.CallIn(toast2, 8, groupText.Handle, "IToastNotification2.put_Group");
            }

            WinRt.CallInBool(toast2, 10, suppressPopup, "IToastNotification2.put_SuppressPopup");

            notifier = Notifier();
            WinRt.CallIn(notifier, 6, toast, "IToastNotifier.Show");
        }
        finally
        {
            WinRt.Release(notifier);
            WinRt.Release(expiry);
            WinRt.Release(toast2);
            WinRt.Release(toast);
            WinRt.Release(factory);
            WinRt.Release(documentIO);
            WinRt.Release(document);
        }
    }

    public ToastSettingReading ReadSetting()
    {
        WinRt.EnsureApartment();
        nint notifier = 0;
        try
        {
            notifier = Notifier();

            // IToastNotifier.get_Setting: Windows' own answer to "will this app's toasts show". For an AppUserModelID
            // Windows does not know it fails with 0x80070490 rather than answering, which is how a missing registration shows.
            return ToastSettingReading.FromValue(WinRt.CallOut32(notifier, 8, "IToastNotifier.get_Setting"));
        }
        catch (ToastPlatformException ex)
        {
            return ToastSettingReading.FromError(ex.HResult);
        }
        finally
        {
            WinRt.Release(notifier);
        }
    }

    public void Clear()
    {
        WinRt.EnsureApartment();
        var history = History();
        try
        {
            // IToastNotificationHistory.ClearWithId: every toast of this AppUserModelID leaves the notification centre.
            using var id = new WinRt.HString(identity.AppId);
            WinRt.CallIn(history, 12, id.Handle, "IToastNotificationHistory.ClearWithId");
        }
        finally
        {
            WinRt.Release(history);
        }
    }

    /// <summary>
    /// The identity's toasts still in the notification centre, with their tag, group and expiry (the real check reads
    /// them; the app never does).
    /// </summary>
    public IReadOnlyList<ShownToast> ReadHistory()
    {
        WinRt.EnsureApartment();
        var history = History();
        nint history2 = 0, list = 0;
        var result = new List<ShownToast>();
        try
        {
            history2 = WinRt.QueryInterface(history, WinRt.IidToastNotificationHistory2, "IToastNotificationHistory2");
            using (var id = new WinRt.HString(identity.AppId))
            {
                list = WinRt.CallInOut(history2, 7, id.Handle, "IToastNotificationHistory2.GetHistoryWithId");
            }

            // IVectorView<ToastNotification>: GetAt is slot 6, get_Size slot 7.
            var size = WinRt.CallOut32(list, 7, "IVectorView.get_Size");
            for (var i = 0; i < size; i++)
            {
                nint toast = 0, toast2 = 0, expiry = 0;
                try
                {
                    toast = WinRt.CallInOut(list, 6, i, "IVectorView.GetAt");
                    toast2 = WinRt.QueryInterface(toast, WinRt.IidToastNotification2, "IToastNotification2");
                    var tag = WinRt.TakeString(WinRt.CallOut(toast2, 7, "IToastNotification2.get_Tag"));
                    var group = WinRt.TakeString(WinRt.CallOut(toast2, 9, "IToastNotification2.get_Group"));
                    expiry = WinRt.CallOut(toast, 8, "IToastNotification.get_ExpirationTime");
                    DateTimeOffset? expires = expiry == 0
                        ? null
                        : DateTimeOffset.FromFileTime(WinRt.CallOut64(expiry, 6, "IReference<DateTime>.get_Value"));
                    result.Add(new ShownToast(tag, group, expires));
                }
                finally
                {
                    WinRt.Release(expiry);
                    WinRt.Release(toast2);
                    WinRt.Release(toast);
                }
            }
        }
        finally
        {
            WinRt.Release(list);
            WinRt.Release(history2);
            WinRt.Release(history);
        }

        return result;
    }

    // ToastNotificationManager.CreateToastNotifierWithId(appId): the notifier for this identity (not the process's own).
    private nint Notifier()
    {
        var statics = WinRt.Factory(Manager, WinRt.IidToastNotificationManagerStatics);
        try
        {
            using var id = new WinRt.HString(identity.AppId);
            return WinRt.CallInOut(statics, 7, id.Handle, "IToastNotificationManagerStatics.CreateToastNotifierWithId");
        }
        finally
        {
            WinRt.Release(statics);
        }
    }

    // ToastNotificationManager.History (IToastNotificationManagerStatics2.get_History).
    private static nint History()
    {
        var statics = WinRt.Factory(Manager, WinRt.IidToastNotificationManagerStatics2);
        try
        {
            return WinRt.CallOut(statics, 6, "IToastNotificationManagerStatics2.get_History");
        }
        finally
        {
            WinRt.Release(statics);
        }
    }

    // PropertyValue.CreateDateTime (IPropertyValueStatics slot 21) gives an IPropertyValue; put_ExpirationTime wants its
    // IReference<DateTime> interface.
    private static nint DateTimeReference(DateTimeOffset time)
    {
        var statics = WinRt.Factory("Windows.Foundation.PropertyValue", WinRt.IidPropertyValueStatics);
        nint boxed = 0;
        try
        {
            boxed = WinRt.CallIn64Out(statics, 21, time.ToFileTime(), "IPropertyValueStatics.CreateDateTime");
            return WinRt.QueryInterface(boxed, WinRt.IidReferenceOfDateTime, "IReference<DateTime>");
        }
        finally
        {
            WinRt.Release(boxed);
            WinRt.Release(statics);
        }
    }
}

/// <summary>A toast in the notification centre, as the history reports it.</summary>
public sealed record ShownToast(string Tag, string Group, DateTimeOffset? ExpiresAt);
