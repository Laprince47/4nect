using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace FourNect.Services;

/// <summary>
/// Captures audio exclusively from a target process tree using the Windows 10/11
/// WASAPI Process Loopback API (VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK).
/// </summary>
public sealed class ProcessLoopbackCapture : IDisposable
{
    private const string VirtualAudioDeviceProcessLoopback = "VAD\\Process_Loopback";
    private const int AudioClientActivationTypeProcessLoopback = 1;
    private const int ProcessLoopbackModeIncludeTargetProcessTree = 0;
    private const ushort VtBlob = 65;

    // AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY
    private const uint AutoConvertFlags = 0x88000000u;

    [ComImport]
    [Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientProcessLoopbackParams
    {
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientActivationParams
    {
        public int ActivationType;
        public AudioClientProcessLoopbackParams LoopbackParams;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariantBlob
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public uint cbSize;
        [FieldOffset(16)] public IntPtr pBlobData;
    }

    private sealed class ActivationCompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private readonly TaskCompletionSource<IAudioClient> _tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IAudioClient> Task => _tcs.Task;

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
        {
            try
            {
                activateOperation.GetActivateResult(out int hr, out object activatedInterface);
                if (hr < 0)
                {
                    _tcs.TrySetException(Marshal.GetExceptionForHR(hr) ?? new COMException("Ошибка активации аудиопотока приложения", hr));
                    return;
                }

                if (activatedInterface is IAudioClient client)
                {
                    _tcs.TrySetResult(client);
                }
                else
                {
                    _tcs.TrySetException(new InvalidCastException("Не удалось получить интерфейс IAudioClient для захвата приложения."));
                }
            }
            catch (Exception ex)
            {
                _tcs.TrySetException(ex);
            }
        }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [In, MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [In] IntPtr activationParams,
        [In] IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    private readonly Action<byte[], int, WaveFormat> _onData;
    private readonly Action<Exception?> _onStopped;
    private AudioClient? _audioClient;
    private Thread? _captureThread;
    private CancellationTokenSource? _cts;
    private EventWaitHandle? _frameEvent;
    private WaveFormat _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    private bool _disposed;

    public int TargetProcessId { get; private set; }
    public bool IsRunning { get; private set; }

    public ProcessLoopbackCapture(Action<byte[], int, WaveFormat> onData, Action<Exception?> onStopped)
    {
        _onData = onData;
        _onStopped = onStopped;
    }

    public void Start(int rootProcessId)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ProcessLoopbackCapture));
        Stop();

        TargetProcessId = rootProcessId;
        var rawClient = ActivateProcessLoopbackClientAsync(rootProcessId).GetAwaiter().GetResult();

        var client = new AudioClient(rawClient);
        var fmt = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        var flags = AudioClientStreamFlags.Loopback |
                    AudioClientStreamFlags.EventCallback |
                    (AudioClientStreamFlags)AutoConvertFlags;

        var frameEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
        try
        {
            client.Initialize(AudioClientShareMode.Shared, flags, 200_000, 0, fmt, Guid.Empty);
            client.SetEventHandle(frameEvent.SafeWaitHandle.DangerousGetHandle());
            client.Start();
        }
        catch
        {
            frameEvent.Dispose();
            client.Dispose();
            throw;
        }

        _waveFormat = fmt;
        _audioClient = client;
        _frameEvent = frameEvent;
        _cts = new CancellationTokenSource();
        IsRunning = true;

        var token = _cts.Token;
        _captureThread = new Thread(() => CaptureLoop(client, frameEvent, fmt, token))
        {
            IsBackground = true,
            Name = $"ProcessLoopback-{rootProcessId}"
        };
        _captureThread.Start();
    }

    private static Task<IAudioClient> ActivateProcessLoopbackClientAsync(int rootProcessId)
    {
        return Task.Run(async () =>
        {
            var activationParams = new AudioClientActivationParams
            {
                ActivationType = AudioClientActivationTypeProcessLoopback,
                LoopbackParams = new AudioClientProcessLoopbackParams
                {
                    TargetProcessId = (uint)rootProcessId,
                    ProcessLoopbackMode = ProcessLoopbackModeIncludeTargetProcessTree
                }
            };

            int apSize = Marshal.SizeOf<AudioClientActivationParams>();
            IntPtr pAp = Marshal.AllocHGlobal(apSize);
            IntPtr pPv = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.StructureToPtr(activationParams, pAp, false);
                for (int i = 0; i < 24; i++)
                    Marshal.WriteByte(pPv, i, 0);

                var pv = new PropVariantBlob
                {
                    vt = VtBlob,
                    cbSize = (uint)apSize,
                    pBlobData = pAp
                };
                Marshal.StructureToPtr(pv, pPv, false);

                var handler = new ActivationCompletionHandler();
                ActivateAudioInterfaceAsync(
                    VirtualAudioDeviceProcessLoopback,
                    typeof(IAudioClient).GUID,
                    pPv,
                    handler,
                    out _);

                return await handler.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            finally
            {
                Marshal.FreeHGlobal(pPv);
                Marshal.FreeHGlobal(pAp);
            }
        });
    }

    private void CaptureLoop(AudioClient client, EventWaitHandle frameEvent, WaveFormat fmt, CancellationToken ct)
    {
        Exception? stopEx = null;
        int bytesPerFrame = fmt.BlockAlign;
        byte[] scratch = new byte[fmt.AverageBytesPerSecond / 5];

        try
        {
            var captureClient = client.AudioCaptureClient;

            while (!ct.IsCancellationRequested)
            {
                frameEvent.WaitOne(40);
                if (ct.IsCancellationRequested) break;

                int packetLength = captureClient.GetNextPacketSize();
                while (packetLength > 0 && !ct.IsCancellationRequested)
                {
                    IntPtr dataPtr = captureClient.GetBuffer(
                        out int numFramesRead,
                        out AudioClientBufferFlags bufferFlags);

                    int bytesAvailable = numFramesRead * bytesPerFrame;
                    if (bytesAvailable > 0)
                    {
                        if (scratch.Length < bytesAvailable)
                            scratch = new byte[bytesAvailable * 2];

                        if (bufferFlags.HasFlag(AudioClientBufferFlags.Silent))
                        {
                            Array.Clear(scratch, 0, bytesAvailable);
                        }
                        else
                        {
                            Marshal.Copy(dataPtr, scratch, 0, bytesAvailable);
                        }

                        captureClient.ReleaseBuffer(numFramesRead);
                        _onData(scratch, bytesAvailable, fmt);
                    }
                    else
                    {
                        captureClient.ReleaseBuffer(numFramesRead);
                    }

                    packetLength = captureClient.GetNextPacketSize();
                }
            }
        }
        catch (Exception ex)
        {
            stopEx = ex;
        }
        finally
        {
            IsRunning = false;
            try { client.Stop(); } catch { }
            _onStopped(stopEx);
        }
    }

    public void Stop()
    {
        IsRunning = false;

        var cts = _cts;
        _cts = null;
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
        }

        var thread = _captureThread;
        _captureThread = null;
        if (thread != null && thread != Thread.CurrentThread)
        {
            try { thread.Join(350); } catch { }
        }

        if (_audioClient != null)
        {
            try { _audioClient.Stop(); } catch { }
            try { _audioClient.Dispose(); } catch { }
            _audioClient = null;
        }

        if (_frameEvent != null)
        {
            try { _frameEvent.Dispose(); } catch { }
            _frameEvent = null;
        }

        cts?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
