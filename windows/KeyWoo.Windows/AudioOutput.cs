using KeyWoo.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace KeyWoo.Windows;

internal sealed record SoundOutputDevice(string Id, string Name);

internal sealed class AudioOutput : IDisposable, IWaveProvider {
    private WasapiOut? output;
    private MMDevice? endpoint;
    private readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer recovery;
    private readonly MMDeviceEnumerator devices;
    private readonly DeviceNotifications notifications;
    private int attempts;
    private volatile bool disposed;
    public SampleMixer Mixer { get; }
    public string? OutputDeviceId { get; set; }
    public bool UsingFallback { get; private set; }
    public SoundOutputDevice[] OutputDevices() {
        var available = new List<SoundOutputDevice>();
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) {
            using (device) available.Add(new(device.ID, device.FriendlyName));
        }
        return available.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    public WaveFormat WaveFormat { get; }=WaveFormat.CreateIeeeFloatWaveFormat(SampleBank.SampleRate,2);
    public event Action<string>? Failed;
    public event Action? Recovered;
    public AudioOutput(SampleBank bank) {
        Mixer=new(bank);
        recovery=new DispatcherTimer(DispatcherPriority.Background,dispatcher){Interval=TimeSpan.FromMilliseconds(500)};
        recovery.Tick+=(_,_)=>{
            recovery.Stop();if(disposed)return;attempts++;
            try{RestartCore();Recovered?.Invoke();}catch(Exception ex){Failed?.Invoke(ex.Message);}
        };
        devices=new MMDeviceEnumerator();notifications=new DeviceNotifications(OnEndpointChanged);
        try{devices.RegisterEndpointNotificationCallback(notifications);}catch{devices.Dispose();throw;}
    }
    public void Start() {
        if(disposed||output is not null)return;
        try {
            if (!string.IsNullOrEmpty(OutputDeviceId)) {
                try {
                    OpenEndpoint(devices.GetDevice(OutputDeviceId));
                    UsingFallback = false;
                    return;
                } catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException) {
                    // Retain the selected endpoint; notifications reconnect it when it returns.
                }
            }
            OpenEndpoint(devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console));
            UsingFallback = !string.IsNullOrEmpty(OutputDeviceId);
        } catch {
            QueueRecovery(false);
            throw;
        }
    }
    private void OpenEndpoint(MMDevice selected) {
        WasapiOut? device = null;
        try {
            device = new WasapiOut(selected, AudioClientShareMode.Shared, true, 20);
            device.Init(this);
            var activeDevice = device;
            device.PlaybackStopped += (_, e) => {
                if (e.Exception is null || disposed || !ReferenceEquals(output, activeDevice)) return;
                Failed?.Invoke(e.Exception.Message);
                QueueRecovery(false);
            };
            output = device;
            endpoint = selected;
            device.Play();
        } catch {
            output = null;
            endpoint = null;
            try { device?.Dispose(); } finally { selected.Dispose(); }
            throw;
        }
    }
    // COM callbacks only schedule work. Device activation, teardown and retries
    // run on the UI dispatcher, never in the audio callback or keyboard hook.
    public void Restart() { attempts=0;recovery.Stop();RestartCore(); }
    private void RestartCore() { StopOutput();Mixer.Reset();Start(); }
    private void OnEndpointChanged(string? id, bool defaultChanged) {
        if (disposed || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() => {
            if (disposed) return;
            bool followsDefault = UsingFallback || string.IsNullOrEmpty(OutputDeviceId) || output is null;
            if ((defaultChanged && followsDefault) || (!defaultChanged && id == OutputDeviceId)) ScheduleRecovery(true);
        });
    }
    private void QueueRecovery(bool deviceChanged) {
        if(disposed||dispatcher.HasShutdownStarted)return;
        dispatcher.BeginInvoke(()=>ScheduleRecovery(deviceChanged));
    }
    private void ScheduleRecovery(bool deviceChanged) {
        if(disposed)return;
        if(deviceChanged)attempts=0;
        if(attempts<3){recovery.Stop();recovery.Start();}
    }
    private void StopOutput(){
        var old=output; var oldEndpoint=endpoint;
        output=null; endpoint=null;
        try { old?.Stop(); } finally {
            try { old?.Dispose(); } finally { oldEndpoint?.Dispose(); }
        }
    }
    public int Read(byte[] buffer,int offset,int count) {count-=count%8;Mixer.Read(MemoryMarshal.Cast<byte,float>(buffer.AsSpan(offset,count)));return count;}
    public void Dispose(){if(disposed)return;disposed=true;recovery.Stop();try{devices.UnregisterEndpointNotificationCallback(notifications);}finally{devices.Dispose();StopOutput();}}
    private sealed class DeviceNotifications(Action<string?, bool> changed) : IMMNotificationClient {
        public void OnDefaultDeviceChanged(DataFlow flow,Role role,string id){if(flow==DataFlow.Render&&role==Role.Console)changed(id,true);}
        public void OnDeviceAdded(string id)=>changed(id,false);
        public void OnDeviceRemoved(string id)=>changed(id,false);
        public void OnDeviceStateChanged(string id,DeviceState state)=>changed(id,false);
        public void OnPropertyValueChanged(string id,PropertyKey key){}
    }
}
