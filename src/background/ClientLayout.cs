using System;
using System.IO.MemoryMappedFiles;
using System.Threading;
using System.Windows;

// Coordinates in the same full-window pixel space as the wallpaper shader.
internal struct ClientLayout
{
    internal Size Size;
    internal double Servers, Chat, Members, Top, Header;
    internal bool Measured;

    internal double ChatDivider(double width)
    {
        return Size.Width > 0 ? Chat * width / Size.Width : 0;
    }

    internal static ClientLayout Estimate(Size size, double dpiScale)
    {
        double unit = Math.Min(dpiScale > 0 ? dpiScale : 1, Math.Min(size.Width / 800, size.Height / 300));
        return new ClientLayout {
            Size = size, Servers = 64 * unit, Chat = 304 * unit,
            Members = size.Width - 240 * unit, Top = 32 * unit, Header = 80 * unit
        };
    }

    internal bool Equals(ClientLayout other)
    {
        return Size == other.Size && Servers == other.Servers && Chat == other.Chat &&
            Members == other.Members && Top == other.Top && Header == other.Header && Measured == other.Measured;
    }

    internal static bool TryRead(MemoryMappedViewAccessor view, IntPtr window, Size size, out ClientLayout layout)
    {
        layout = new ClientLayout();
        const int offset = BadgeView.Preview;
        long revision = view.ReadInt64(offset + 8);
        if (revision == 0 || (revision & 1) != 0) return false;
        Thread.MemoryBarrier();
        if (view.ReadInt64(offset + 16) != window.ToInt64()) return false;
        int width = view.ReadInt32(offset + 24), height = view.ReadInt32(offset + 28);
        double servers = view.ReadSingle(offset + 32), chat = view.ReadSingle(offset + 36);
        double members = view.ReadSingle(offset + 40), top = view.ReadSingle(offset + 44);
        double header = view.ReadSingle(offset + 48);
        Thread.MemoryBarrier();
        if (view.ReadInt64(offset + 8) != revision ||
            !(width > 0 && height > 0 && servers > 0 && servers < chat && chat < members &&
              members <= width && top >= 0 && header >= top && header < height)) return false;
        // GetClientRect may be DPI-virtualized on another monitor. Reject stale
        // aspect ratios during a resize, but keep the renderer's pixel grid.
        if (Math.Abs(size.Width * height - size.Height * width) > width + height) return false;
        layout = new ClientLayout {
            Size = new Size(width, height), Servers = servers, Chat = chat, Members = members,
            Top = top, Header = header > top ? header : Math.Min(height, top + .75 * servers),
            Measured = true
        };
        return true;
    }
}
