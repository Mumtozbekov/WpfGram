using System;
using System.Diagnostics;
using System.IO;

namespace WpfGram.Shell
{
    /// <summary>Reads and changes the app settings; every change is saved and announced.</summary>
    public interface ISettingsService
    {
        /// <summary>A copy of the current settings (changing it has no effect; use <see cref="Update"/>).</summary>
        AppSettings Current { get; }

        /// <summary>Applies <paramref name="change"/>, saves the file and raises <see cref="Changed"/> if anything changed.</summary>
        void Update(Action<AppSettings> change);

        /// <summary>(old, new) settings. Raised on the thread that called <see cref="Update"/>.</summary>
        event Action<AppSettings, AppSettings>? Changed;
    }

    /// <summary><see cref="ISettingsService"/> over %LocalAppData%\WpfGram\settings.json.</summary>
    public sealed class SettingsService : ISettingsService
    {
        private readonly object _gate = new();
        private readonly string _path;
        private AppSettings _settings;

        public SettingsService(string path)
        {
            _path = path;
            _settings = AppSettings.Load(path);
        }

        public event Action<AppSettings, AppSettings>? Changed;

        public AppSettings Current
        {
            get
            {
                lock (_gate)
                    return _settings.Clone();
            }
        }

        public void Update(Action<AppSettings> change)
        {
            AppSettings old, updated;
            lock (_gate)
            {
                old = _settings.Clone();
                updated = _settings.Clone();
                change(updated);
                if (System.Text.Json.JsonSerializer.Serialize(updated) == System.Text.Json.JsonSerializer.Serialize(old))
                    return;
                _settings = updated;
                try
                {
                    updated.Save(_path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Still applied for this run; the user just loses it after a restart.
                    Debug.WriteLine($"[SettingsService] Could not save: {ex}");
                }
            }
            Changed?.Invoke(old, updated.Clone());
        }
    }
}
