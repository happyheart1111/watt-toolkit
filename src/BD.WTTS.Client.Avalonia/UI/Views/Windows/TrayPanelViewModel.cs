using Avalonia.Threading;
using BD.WTTS.Client.Resources;

namespace BD.WTTS.UI.Views.Windows;

sealed class TrayPanelViewModel : ReactiveObject, IDisposable
{
    const string NoSample = TrayAccelerationText.NoSample;

    readonly SerialDisposable acceleratorSubscription = new();
    TrayMenuItem? accelerator;
    TrayToggleState acceleratorState;
    TrayAccelerationSession? accelerationSession;
    DispatcherTimer? sessionTimer;
    bool readingTraffic;
    string accelerationDuration = NoSample;
    long elapsedSeconds = -1;
    TrayTrafficSample? traffic;
    string uploadTraffic = NoSample;
    string downloadTraffic = NoSample;
    bool projectsExpanded;

    public ICommand? AccelerationCommand => accelerator?.Command;
    public object? AccelerationCommandParameter => accelerator?.CommandParameter;
    public bool IsAccelerationOn => IsOn(acceleratorState);
    public bool CanToggleAcceleration => AccelerationCommand != null && CanToggle(acceleratorState);
    public string AccelerationStatus => TrayAccelerationText.StatusText(acceleratorState);
    public bool HasAccelerationSession => accelerationSession != null;
    public IReadOnlyList<string> AccelerationProjects => accelerationSession?.Projects ?? [];
    public bool HasAccelerationProjects => AccelerationProjects.Count > 0;
    public string AccelerationDuration => accelerationDuration;
    public string UploadTraffic => uploadTraffic;
    public string DownloadTraffic => downloadTraffic;

    public bool AreProjectsExpanded
    {
        get => projectsExpanded;
        set
        {
            if (value && HasAccelerationSession)
                SetProjectsExpanded(true);
            else if (AreProjectsExpanded)
                SetProjectsExpanded(false);
        }
    }

    void SetProjectsExpanded(bool value)
    {
        if (projectsExpanded == value)
            return;
        projectsExpanded = value;
        this.RaisePropertyChanged(nameof(AreProjectsExpanded));
    }

    public void SetAccelerator(TrayMenuItem? item, TrayToggleState initialState)
    {
        if (ReferenceEquals(accelerator, item) && item != null)
            return;
        acceleratorSubscription.Disposable = null;
        accelerator = item;
        this.RaisePropertyChanged(nameof(AccelerationCommand));
        this.RaisePropertyChanged(nameof(AccelerationCommandParameter));
        SetAcceleratorState(initialState);
        if (item?.ToggleState is { } states)
            acceleratorSubscription.Disposable = states.ObserveOn(RxSchedulers.MainThreadScheduler).Subscribe(SetAcceleratorState);
    }

    void SetAcceleratorState(TrayToggleState value)
    {
        acceleratorState = value;
        this.RaisePropertyChanged(nameof(IsAccelerationOn));
        this.RaisePropertyChanged(nameof(CanToggleAcceleration));
        this.RaisePropertyChanged(nameof(AccelerationStatus));
        UpdateAccelerationSession(IsOn(value) ? accelerator?.GetAccelerationSession?.Invoke() : null);
    }

    void UpdateAccelerationSession(TrayAccelerationSession? session)
    {
        if (!ReferenceEquals(accelerationSession, session))
        {
            accelerationSession = session;
            elapsedSeconds = -1;
            SetTraffic(null);
            if (session == null)
            {
                this.RaiseAndSetIfChanged(ref accelerationDuration, NoSample, nameof(AccelerationDuration));
                AreProjectsExpanded = false;
            }
            this.RaisePropertyChanged(nameof(HasAccelerationSession));
            this.RaisePropertyChanged(nameof(AccelerationProjects));
            this.RaisePropertyChanged(nameof(HasAccelerationProjects));
        }

        if (session == null || acceleratorState != TrayToggleState.On)
        {
            sessionTimer?.Stop();
            return;
        }

        if (sessionTimer == null)
        {
            sessionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            sessionTimer.Tick += (_, _) => UpdateSessionMetrics();
        }
        sessionTimer.Start();
        UpdateSessionMetrics();
    }

    void UpdateSessionMetrics()
    {
        if (accelerationSession is not { } session || acceleratorState != TrayToggleState.On)
            return;

        var elapsed = Stopwatch.GetElapsedTime(session.StartedTimestamp);
        var seconds = elapsed.Ticks / TimeSpan.TicksPerSecond;
        if (elapsedSeconds != seconds)
        {
            elapsedSeconds = seconds;
            this.RaiseAndSetIfChanged(ref accelerationDuration, $"{seconds / 3600:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}", nameof(AccelerationDuration));
        }

        if (!readingTraffic)
            _ = ReadTrafficAsync(session);
    }

    async Task ReadTrafficAsync(TrayAccelerationSession session)
    {
        readingTraffic = true;
        TrayTrafficSample? sample = null;
        try
        {
            // The existing IPC call is synchronous; do not block the popup dispatcher.
            sample = await Task.Run(session.ReadTraffic);
        }
        catch (Exception ex)
        {
            Log.Error(nameof(TrayPanelViewModel), ex, "Could not read tray accelerator traffic.");
        }
        finally
        {
            readingTraffic = false;
        }

        if (ReferenceEquals(accelerationSession, session) && acceleratorState == TrayToggleState.On)
            SetTraffic(sample);
    }

    void SetTraffic(TrayTrafficSample? sample)
    {
        if (traffic == sample)
            return;
        var previous = traffic;
        traffic = sample;
        if (previous?.UploadedBytes != sample?.UploadedBytes || previous?.UploadBytesPerSecond != sample?.UploadBytesPerSecond)
            this.RaiseAndSetIfChanged(ref uploadTraffic, sample is { } up ? TrayAccelerationText.FormatTraffic(up.UploadBytesPerSecond, up.UploadedBytes) : NoSample, nameof(UploadTraffic));
        if (previous?.DownloadedBytes != sample?.DownloadedBytes || previous?.DownloadBytesPerSecond != sample?.DownloadBytesPerSecond)
            this.RaiseAndSetIfChanged(ref downloadTraffic, sample is { } down ? TrayAccelerationText.FormatTraffic(down.DownloadBytesPerSecond, down.DownloadedBytes) : NoSample, nameof(DownloadTraffic));
    }

    internal static bool IsOn(TrayToggleState state) => state is TrayToggleState.On or TrayToggleState.Stopping;

    internal static bool CanToggle(TrayToggleState state) => state is TrayToggleState.On or TrayToggleState.Off;

    public void Dispose()
    {
        sessionTimer?.Stop();
        accelerationSession = null;
        acceleratorSubscription.Dispose();
    }
}
