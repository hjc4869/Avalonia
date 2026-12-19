using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Logging;
using Avalonia.Platform;
using Avalonia.Threading;
using Tmds.DBus.Protocol;
using Avalonia.FreeDesktop.DBus;

namespace Avalonia.FreeDesktop
{
    /// <summary>
    /// Registers the item under the unique name of its own connection, so a sandbox needs no permission
    /// to own a name. Hosts drop an item only when that name leaves the bus, so a hide closes the
    /// connection and the next show opens a new one.
    /// </summary>
    internal class DBusTrayIconImpl : ITrayIconImpl
    {
        public static readonly (int, int, byte[]) EmptyPixmap = (1, 1, [255, 0, 0, 0]);

        private readonly TrayMenuExporter? _menuExporter;
        private ItemConnection? _itemConnection;
        private DBusConnection? _pendingConnection;
        private (int, int, byte[]) _icon = EmptyPixmap;
        private string? _tooltipText;
        private bool _isDisposed;
        private bool _isVisible = true;

        public bool IsActive { get; private set; }
        public INativeMenuExporter? MenuExporter => _menuExporter;
        public Action? OnClicked { get; set; }
        public Func<IWindowIconImpl?, uint[]>? IconConverterDelegate { get; set; }

        public DBusTrayIconImpl()
        {
            var connection = DBusHelper.TryCreateNewConnection();

            if (connection is null)
            {
                Logger.TryGet(LogEventLevel.Error, "DBUS")
                    ?.Log(this, "Unable to get a dbus connection for system tray icons.");

                return;
            }

            IsActive = true;
            _menuExporter = new TrayMenuExporter();
            _itemConnection = new ItemConnection(this, connection);
        }

        private async void ConnectAsync()
        {
            DBusConnection? connection = null;
            try
            {
                connection = new DBusConnection(new DBusConnectionOptions(DBusAddress.Session!) { AutoConnect = false });
                _pendingConnection = connection;
                await connection.ConnectAsync();
            }
            catch (Exception e)
            {
                connection?.Dispose();
                // A hide or Dispose closes the pending connection, which ends the connect.
                if (connection is null || ReferenceEquals(_pendingConnection, connection))
                {
                    _pendingConnection = null;
                    Logger.TryGet(LogEventLevel.Error, "DBUS")
                        ?.Log(this, "Unable to connect to dbus for the system tray icon.\n{Exception}", e);
                }

                return;
            }

            if (!ReferenceEquals(_pendingConnection, connection))
            {
                connection.Dispose();
                return;
            }

            _pendingConnection = null;
            _itemConnection = new ItemConnection(this, connection);
        }

        public void Dispose()
        {
            IsActive = false;
            _isDisposed = true;
            _pendingConnection?.Dispose();
            _pendingConnection = null;
            _itemConnection?.Dispose();
            _itemConnection = null;
        }

        public void SetIcon(IWindowIconImpl? icon)
        {
            if (_isDisposed || IconConverterDelegate is null)
                return;

            if (icon is null)
            {
                _icon = EmptyPixmap;
                _itemConnection?.Item.SetIcon(_icon);
                return;
            }

            var x11iconData = IconConverterDelegate(icon);

            if (x11iconData.Length == 0)
                return;

            var w = (int)x11iconData[0];
            var h = (int)x11iconData[1];

            var pixLength = w * h;
            var pixByteArrayCounter = 0;
            var pixByteArray = new byte[w * h * 4];

            for (var i = 0; i < pixLength; i++)
            {
                var rawPixel = x11iconData[i + 2];
                pixByteArray[pixByteArrayCounter++] = (byte)((rawPixel & 0xFF000000) >> 24);
                pixByteArray[pixByteArrayCounter++] = (byte)((rawPixel & 0xFF0000) >> 16);
                pixByteArray[pixByteArrayCounter++] = (byte)((rawPixel & 0xFF00) >> 8);
                pixByteArray[pixByteArrayCounter++] = (byte)(rawPixel & 0xFF);
            }

            _icon = (w, h, pixByteArray);
            _itemConnection?.Item.SetIcon(_icon);
        }

        public void SetIsVisible(bool visible)
        {
            if (!IsActive || visible == _isVisible)
                return;

            // Register reads _isVisible. Set it first.
            _isVisible = visible;

            if (visible)
            {
                if (_itemConnection is { } itemConnection)
                    itemConnection.Register();
                else if (_pendingConnection is null)
                    ConnectAsync();
            }
            else
            {
                _pendingConnection?.Dispose();
                _pendingConnection = null;

                // A connection that never exported the item can keep it, since no host has seen it.
                if (_itemConnection is { IsItemExported: true } itemConnection)
                {
                    _itemConnection = null;
                    itemConnection.Dispose();
                }
            }
        }

        public void SetToolTipText(string? text)
        {
            if (_isDisposed || text is null)
                return;
            _tooltipText = text;
            _itemConnection?.Item.SetTitleAndTooltip(_tooltipText);
        }

        /// <summary>
        /// The item and its menu on one connection, registered again with each watcher that takes the name.
        /// </summary>
        private sealed class ItemConnection : IDisposable
        {
            private readonly DBusTrayIconImpl _owner;
            private readonly DBusConnection _connection;
            private readonly INativeMenuExporter _menu;
            private readonly StatusNotifierWatcher _watcher;
            private readonly CancellationTokenSource _watchCts = new();
            private bool _watcherPresent;
            private bool _disposed;

            public ItemConnection(DBusTrayIconImpl owner, DBusConnection connection)
            {
                _owner = owner;
                _connection = connection;

                // The handlers and the watch continue on the context current when they are created.
                using var restoreContext = AvaloniaSynchronizationContext.Ensure(DispatcherPriority.Input);
                var dbusMenuPath = DBusMenuExporter.GenerateDBusMenuObjPath;
                _menu = DBusMenuExporter.TryCreateDetachedNativeMenu(dbusMenuPath, connection);
                Item = new StatusNotifierItemDbusObj(connection, dbusMenuPath);
                Item.ActivationDelegate += () => owner.OnClicked?.Invoke();
                Item.SetTitleAndTooltip(owner._tooltipText);
                Item.SetIcon(owner._icon);
                _watcher = new StatusNotifierWatcher(connection, "org.kde.StatusNotifierWatcher", "/StatusNotifierWatcher");
                owner._menuExporter!.Attach(_menu);
                WatchAsync();
            }

            public StatusNotifierItemDbusObj Item { get; }

            public bool IsItemExported { get; private set; }

            private async void WatchAsync()
            {
                try
                {
                    using var watcher = await _connection.WatchNameOwnerAsync("org.kde.StatusNotifierWatcher");
                    while (true)
                    {
                        var owner = watcher.GetCurrentOwner();
                        _watcherPresent = owner is not null;
                        if (owner is not null)
                        {
                            // A new watcher can take the name with no gap. It does not know the item, so register again.
                            Register();
                            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                                watcher.GetOwnerChangedCancellationToken(owner), _watchCts.Token);
                            try
                            {
                                await Task.Delay(Timeout.Infinite, linked.Token);
                            }
                            catch (OperationCanceledException) when (!_watchCts.IsCancellationRequested)
                            { }
                        }
                        else
                        {
                            try
                            {
                                await watcher.WaitForOwnerAsync(_watchCts.Token);
                            }
                            catch (OperationCanceledException) when (!_watchCts.IsCancellationRequested)
                            { }
                        }
                    }
                }
                catch (Exception) when (_disposed)
                {
                    // Dispose cancels the watch and closes the connection.
                }
                catch (Exception e)
                {
                    // An exception that leaves this method ends the process.
                    Logger.TryGet(LogEventLevel.Error, "DBUS")
                        ?.Log(this, "Interface 'org.kde.StatusNotifierWatcher' is unavailable.\n{Exception}", e);
                }
            }

            public async void Register()
            {
                if (_disposed || !_watcherPresent || !_owner._isVisible)
                    return;

                try
                {
                    // A host that scans the bus finds the item under the name it is registered with, so it
                    // adds no second item.
                    if (!IsItemExported)
                    {
                        _connection.AddMethodHandler(Item);
                        IsItemExported = true;
                    }

                    await _watcher.RegisterStatusNotifierItemAsync(_connection.UniqueName!);

                    if (_disposed)
                        return;

                    Item.SetTitleAndTooltip(_owner._tooltipText);
                    Item.SetIcon(_owner._icon);
                }
                catch (Exception) when (_disposed)
                {
                    // A hide or Dispose closed the connection during the call.
                }
                catch (Exception e)
                {
                    Logger.TryGet(LogEventLevel.Error, "DBUS")
                        ?.Log(this, "Unable to register the system tray icon.\n{Exception}", e);
                }
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                _watchCts.Cancel();
                _owner._menuExporter!.Detach(_menu);
                (_menu as IDisposable)?.Dispose();
                _connection.Dispose();
            }
        }

        /// <summary>
        /// Keeps the menu while no connection exports it and hands it to each new one.
        /// </summary>
        private sealed class TrayMenuExporter : INativeMenuExporter
        {
            private NativeMenu? _menu;
            private INativeMenuExporter? _target;

            public void SetNativeMenu(NativeMenu? menu)
            {
                _menu = menu;
                _target?.SetNativeMenu(menu);
            }

            public void Attach(INativeMenuExporter target)
            {
                _target = target;
                target.SetNativeMenu(_menu);
            }

            public void Detach(INativeMenuExporter target)
            {
                if (ReferenceEquals(_target, target))
                    _target = null;
            }
        }
    }

    /// <summary>
    /// DBus Object used for setting system tray icons.
    /// </summary>
    /// <remarks>
    /// Useful guide: https://web.archive.org/web/20210818173850/https://www.notmart.org/misc/statusnotifieritem/statusnotifieritem.html
    /// </remarks>
    internal class StatusNotifierItemDbusObj : DBusHandler, IStatusNotifierItemHandler, IStatusNotifierItemProperties
    {
        // The item is active, is more important that the item will be shown in some way to the user.
        private const string StatusActive = "Active";
        private string _category = "";
        private string _id = "";
        private string _title = "";
        private ObjectPath _menu;
        private (int, int, byte[])[] _iconPixmap = [];

        public StatusNotifierItemDbusObj(DBusConnection connection, ObjectPath dbusMenuPath)
            : base(connection, "/StatusNotifierItem", handlesChildPaths: false)
        {
            _menu = dbusMenuPath;
        }

        public event Action? ActivationDelegate;

        string IStatusNotifierItemProperties.Category => _category;
        string IStatusNotifierItemProperties.Id => _id;
        string IStatusNotifierItemProperties.Title => _title;
        string IStatusNotifierItemProperties.Status => StatusActive;
        int IStatusNotifierItemProperties.WindowId => 0;
        string IStatusNotifierItemProperties.IconThemePath => "";
        ObjectPath IStatusNotifierItemProperties.Menu => _menu;
        bool IStatusNotifierItemProperties.ItemIsMenu => false;
        string IStatusNotifierItemProperties.IconName => "";
        (int, int, byte[])[] IStatusNotifierItemProperties.IconPixmap => _iconPixmap;
        string IStatusNotifierItemProperties.OverlayIconName => "";
        (int, int, byte[])[] IStatusNotifierItemProperties.OverlayIconPixmap => [];
        string IStatusNotifierItemProperties.AttentionIconName => "";
        (int, int, byte[])[] IStatusNotifierItemProperties.AttentionIconPixmap => [];
        string IStatusNotifierItemProperties.AttentionMovieName => "";
        (string, (int, int, byte[])[], string, string) IStatusNotifierItemProperties.ToolTip => ("", [], _title, "");

        ValueTask IStatusNotifierItemHandler.HandleGetPropertyAsync(IStatusNotifierItemHandler.GetPropertyContext context)
            => context.Handle(this);

        ValueTask IStatusNotifierItemHandler.HandleGetAllPropertiesAsync(IStatusNotifierItemHandler.GetAllPropertiesContext context)
            => context.Handle(this);

        ValueTask IStatusNotifierItemHandler.ContextMenuAsync(int x, int y) => new();

        ValueTask IStatusNotifierItemHandler.ActivateAsync(int x, int y)
        {
            ActivationDelegate?.Invoke();
            return new ValueTask();
        }

        ValueTask IStatusNotifierItemHandler.SecondaryActivateAsync(int x, int y) => new();

        ValueTask IStatusNotifierItemHandler.ScrollAsync(int delta, string orientation) => new();

        public void InvalidateAll()
        {
            Connection.EmitNewTitle(Path);
            Connection.EmitNewIcon(Path);
            Connection.EmitNewAttentionIcon(Path);
            Connection.EmitNewOverlayIcon(Path);
            Connection.EmitNewToolTip(Path);
            Connection.EmitNewStatus(Path, StatusActive);
        }

        public void SetIcon((int, int, byte[]) dbusPixmap)
        {
            _iconPixmap = [dbusPixmap];
            InvalidateAll();
        }

        public void SetTitleAndTooltip(string? text)
        {
            if (text is null)
                return;

            _id = text;
            _category = "ApplicationStatus";
            _title = text;
            InvalidateAll();
        }
    }
}
