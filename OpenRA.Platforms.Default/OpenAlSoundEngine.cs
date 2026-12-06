#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenAL;

namespace OpenRA.Platforms.Default
{
	sealed class OpenAlSoundEngine : ISoundEngine
	{
		public bool Dummy => false;

		public SoundDevice[] AvailableDevices()
		{
			var defaultDevices = new[]
			{
				new SoundDevice(null, "Default Output"),
			};

			var physicalDevices = PhysicalDevices().Select(d => new SoundDevice(d, d));
			return defaultDevices.Concat(physicalDevices).ToArray();
		}

		sealed class PoolSlot
		{
			public bool IsActive;
			public int FrameStarted;
			public WPos Pos;
			public bool IsRelative;
			public OpenAlSoundSource SoundSource;
			public OpenAlSound Sound;
		}

		const int MaxInstancesPerFrame = 3;
		const int GroupDistance = 2730;
		const int GroupDistanceSqr = GroupDistance * GroupDistance;

		// https://github.com/kcat/openal-soft/issues/580
		// https://github.com/kcat/openal-soft/blob/b6aa73b26004afe63d83097f2f91ecda9bc25cb9/alc/alc.cpp#L3191-L3203
		const int PoolSize = 256;

		static readonly float[] ListenerOrientation = [0f, 0f, 1f, 0f, -1f, 0f];

		readonly Dictionary<uint, PoolSlot> sourcePool = new(PoolSize);
		float volume = 1f;
		WPos lastListenerPosition = new(int.MinValue, int.MinValue, int.MinValue);
		IntPtr device;
		IntPtr context;

		static string[] QueryDevices(string label, int type)
		{
			// Clear error bit
			ALC10.alcGetError(IntPtr.Zero);

			// Returns a null separated list of strings, terminated by two nulls.
			var devicesPtr = ALC10.alcGetString(IntPtr.Zero, type);
			if (devicesPtr == IntPtr.Zero || ALC10.alcGetError(IntPtr.Zero) != ALC10.ALC_NO_ERROR)
			{
				Log.Write("sound", $"Failed to query OpenAL device list using {label}");
				return [];
			}

			if (Marshal.ReadByte(devicesPtr, 0) == 0)
				return [];

			var devices = new List<string>();
			var buffer = new List<byte>();
			var offset = 0;
			const int MaxBytes = 65536;

			while (offset < MaxBytes)
			{
				var b = Marshal.ReadByte(devicesPtr, offset++);
				if (b != 0)
				{
					buffer.Add(b);
					continue;
				}

				if (buffer.Count == 0)
					break;

				// A null indicates termination of that string, so add that to our list.
				devices.Add(Encoding.UTF8.GetString(buffer.ToArray()));
				buffer.Clear();
			}

			return devices.ToArray();
		}

		static string[] PhysicalDevices()
		{
			// Returns all devices under Windows Vista and newer
			if (ALC11.alcIsExtensionPresent(IntPtr.Zero, "ALC_ENUMERATE_ALL_EXT"))
				return QueryDevices("ALC_ENUMERATE_ALL_EXT", ALC11.ALC_ALL_DEVICES_SPECIFIER);

			if (ALC11.alcIsExtensionPresent(IntPtr.Zero, "ALC_ENUMERATION_EXT"))
				return QueryDevices("ALC_ENUMERATION_EXT", ALC10.ALC_DEVICE_SPECIFIER);

			return [];
		}

		internal static int MakeALFormat(int channels, int bits)
		{
			if (channels == 1)
				return bits == 16 ? AL10.AL_FORMAT_MONO16 : AL10.AL_FORMAT_MONO8;
			else
				return bits == 16 ? AL10.AL_FORMAT_STEREO16 : AL10.AL_FORMAT_STEREO8;
		}

		public OpenAlSoundEngine(string deviceName)
		{
			if (deviceName != null)
				Console.WriteLine("Using sound device `{0}`", deviceName);
			else
				Console.WriteLine("Using default sound device");

			device = ALC10.alcOpenDevice(deviceName);
			if (device == IntPtr.Zero)
			{
				Console.WriteLine("Failed to open device. Falling back to default");
				device = ALC10.alcOpenDevice(null);
				if (device == IntPtr.Zero)
					throw new InvalidOperationException("Can't create OpenAL device");
			}

			context = ALC10.alcCreateContext(device, null);
			if (context == IntPtr.Zero)
			{
				ALC10.alcCloseDevice(device);
				device = IntPtr.Zero;
				throw new InvalidOperationException("Can't create OpenAL context");
			}

			ALC10.alcMakeContextCurrent(context);
			AL10.alListenerfv(AL10.AL_ORIENTATION, ListenerOrientation);
			AL10.alListenerf(EFX.AL_METERS_PER_UNIT, .01f);

			for (var i = 0; i < PoolSize; i++)
			{
				AL10.alGenSources(1, out var source);
				if (AL10.alGetError() != AL10.AL_NO_ERROR)
				{
					Log.Write("sound", $"Failed generating OpenAL source {i}");
					return;
				}

				sourcePool.Add(source, new PoolSlot() { IsActive = false });
			}
		}

		static void ReclaimSlot(uint source, PoolSlot slot)
		{
			AL10.alSourceRewind(source);
			AL10.alSourcei(source, AL10.AL_BUFFER, 0);

			// Make sure we can accurately determine the end of the original sound,
			// even if the source is immediately reused.
			slot.Sound?.UnbindSource();

			slot.SoundSource = null;
			slot.Sound = null;
			slot.IsActive = false;
		}

		bool TryGetSourceFromPool(out uint source)
		{
			foreach (var kv in sourcePool)
			{
				if (!kv.Value.IsActive)
				{
					kv.Value.IsActive = true;
					source = kv.Key;
					return true;
				}
			}

			var found = false;
			var firstFree = 0u;
			foreach (var kv in sourcePool)
			{
				var sound = kv.Value.Sound;
				if (sound != null && sound.Complete)
				{
					var freeSource = kv.Key;
					if (!found)
					{
						firstFree = freeSource;
						found = true;
					}

					ReclaimSlot(freeSource, kv.Value);
				}
			}

			if (!found)
			{
				source = 0;
				return false;
			}

			source = firstFree;
			sourcePool[source].IsActive = true;
			return true;
		}

		public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate)
		{
			return new OpenAlSoundSource(data, data.Length, channels, sampleBits, sampleRate);
		}

		public ISound Play2D(ISoundSource soundSource, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume)
		{
			if (soundSource == null)
			{
				Log.Write("sound", "Attempt to Play2D a null `ISoundSource`");
				return null;
			}

			var alSoundSource = (OpenAlSoundSource)soundSource;

			var currFrame = Game.LocalTick;
			var atten = 1f;

			// Check if max # of instances-per-location reached:
			if (attenuateVolume)
			{
				int instances = 0, activeCount = 0;
				foreach (var kv in sourcePool)
				{
					var s = kv.Value;
					if (!s.IsActive)
						continue;

					// Proactively reclaim finished pool slots so dead sounds never inflate activeCount
					// and permanently attenuate match SFX volume.
					if (s.Sound != null && s.Sound.Complete)
					{
						ReclaimSlot(kv.Key, s);
						continue;
					}

					if (s.IsRelative != relative)
						continue;

					++activeCount;
					if (s.SoundSource != alSoundSource)
						continue;
					if (currFrame - s.FrameStarted >= 5)
						continue;

					// Too far away to count?
					var lensqr = (s.Pos - pos).LengthSquared;
					if (lensqr >= GroupDistanceSqr)
						continue;

					// If we are starting too many instances of the same sound within a short time then stop this one:
					if (++instances == MaxInstancesPerFrame)
						return null;
				}

				// Attenuate a little bit based on number of active sounds:
				atten = 0.66f * ((PoolSize - activeCount * 0.5f) / PoolSize);
			}

			if (!TryGetSourceFromPool(out var source))
				return null;

			var slot = sourcePool[source];
			try
			{
				slot.Pos = pos;
				slot.FrameStarted = currFrame;
				slot.IsRelative = relative;
				slot.SoundSource = alSoundSource;
				var master = currentMasterVolume > 0.0001f ? currentMasterVolume : (Game.Settings?.Sound.SoundVolume ?? 1f);
				var finalVolume = volume * atten;
				var relativeModifier = master > 0.0001f ? finalVolume / master : atten;
				slot.Sound = new OpenAlSound(source, loop, relative, pos, finalVolume, alSoundSource.SampleRate, alSoundSource.Buffer)
				{
					RelativeVolumeModifier = relativeModifier
				};
				return slot.Sound;
			}
			catch
			{
				ReclaimSlot(source, slot);
				throw;
			}
		}

		public ISound Play2DStream(Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume)
		{
			var currFrame = Game.LocalTick;

			if (!TryGetSourceFromPool(out var source))
				return null;

			var slot = sourcePool[source];
			try
			{
				slot.Pos = pos;
				slot.FrameStarted = currFrame;
				slot.IsRelative = relative;
				slot.SoundSource = null;
				slot.Sound = new OpenAlAsyncLoadSound(source, loop, relative, pos, volume, channels, sampleBits, sampleRate, stream);
				return slot.Sound;
			}
			catch
			{
				ReclaimSlot(source, slot);
				throw;
			}
		}

		public float Volume
		{
			get => volume;
			set => AL10.alListenerf(AL10.AL_GAIN, volume = value);
		}

		public void PauseSound(ISound sound, bool paused)
		{
			if (sound == null || sound.Complete)
				return;

			if (sound is OpenAlAsyncLoadSound asyncSound)
			{
				asyncSound.SetPaused(paused);
				return;
			}

			var source = ((OpenAlSound)sound).Source;
			PauseSound(source, paused);
		}

		public void SetAllSoundsPaused(bool paused)
		{
			foreach (var kv in sourcePool)
			{
				var slot = kv.Value;
				if (!slot.IsActive || slot.Sound == null || slot.Sound.Complete)
					continue;

				if (slot.Sound is OpenAlAsyncLoadSound asyncSound)
					asyncSound.SetPaused(paused);
				else
					PauseSound(kv.Key, paused);
			}
		}

		static void PauseSound(uint source, bool paused)
		{
			AL10.alGetSourcei(source, AL10.AL_SOURCE_STATE, out var state);
			if (paused)
			{
				if (state == AL10.AL_PLAYING)
					AL10.alSourcePause(source);
			}
			else if (state == AL10.AL_PAUSED)
				AL10.alSourcePlay(source);
		}

		float currentMasterVolume = 1f;

		public void SetSoundVolume(float volume, ISound music, ISound video)
		{
			currentMasterVolume = volume;
			foreach (var kv in sourcePool)
			{
				var slot = kv.Value;
				if (!slot.IsActive)
					continue;

				var key = kv.Key;
				AL10.alGetSourcei(key, AL10.AL_SOURCE_STATE, out var state);
				if ((state == AL10.AL_PLAYING || state == AL10.AL_PAUSED) &&
					(music == null || key != ((OpenAlSound)music).Source) &&
					(video == null || key != ((OpenAlSound)video).Source))
				{
					var mod = slot.Sound != null ? slot.Sound.RelativeVolumeModifier : 1f;
					AL10.alSourcef(key, AL10.AL_GAIN, volume * mod);
				}
			}
		}

		public void StopSound(ISound sound)
		{
			((OpenAlSound)sound)?.Stop();
		}

		public void StopAllSounds()
		{
			foreach (var kv in sourcePool)
			{
				var slot = kv.Value;
				if (!slot.IsActive)
					continue;

				slot.Sound?.Stop();
				ReclaimSlot(kv.Key, slot);
			}
		}

		public void SetListenerPosition(WPos position)
		{
			if (position == lastListenerPosition)
				return;

			lastListenerPosition = position;

			// Move the listener out of the plane so that sounds near the middle of the screen aren't too positional
			AL10.alListener3f(AL10.AL_POSITION, position.X, position.Y, position.Z + 2133);
		}

		public void SetSoundLooping(bool looping, ISound sound)
		{
			((OpenAlSound)sound)?.SetLooping(looping);
		}

		public void SetSoundPosition(ISound sound, WPos position)
		{
			((OpenAlSound)sound)?.SetPosition(position);
		}

		~OpenAlSoundEngine()
		{
			Dispose(false);
		}

		public void Dispose()
		{
			Dispose(true);
			GC.SuppressFinalize(this);
		}

		bool disposed;

		void Dispose(bool disposing)
		{
			if (!disposing || disposed)
				return;

			disposed = true;

			StopAllSounds();

			if (sourcePool.Count > 0)
				AL10.alDeleteSources(sourcePool.Count, sourcePool.Keys.ToArray());

			sourcePool.Clear();

			if (context != IntPtr.Zero)
			{
				ALC10.alcMakeContextCurrent(IntPtr.Zero);
				ALC10.alcDestroyContext(context);
				context = IntPtr.Zero;
			}

			if (device != IntPtr.Zero)
			{
				ALC10.alcCloseDevice(device);
				device = IntPtr.Zero;
			}
		}
	}

	sealed class OpenAlSoundSource : ISoundSource
	{
		uint buffer;
		bool disposed;

		public uint Buffer => buffer;
		public int SampleRate { get; }

		public OpenAlSoundSource(byte[] data, int byteCount, int channels, int sampleBits, int sampleRate)
		{
			SampleRate = sampleRate;
			AL10.alGenBuffers(1, out buffer);
			AL10.alBufferData(buffer, OpenAlSoundEngine.MakeALFormat(channels, sampleBits), data, byteCount, sampleRate);
		}

		void Dispose(bool disposing)
		{
			if (!disposed)
			{
				if (disposing && buffer != 0)
					AL10.alDeleteBuffers(1, ref buffer);
				buffer = 0;
				disposed = true;
			}
		}

		~OpenAlSoundSource()
		{
			Dispose(false);
		}

		public void Dispose()
		{
			Dispose(true);
			GC.SuppressFinalize(this);
		}
	}

	class OpenAlSound : ISound
	{
		internal uint Source { get; private set; }
		internal float RelativeVolumeModifier = 1f;
		protected readonly float SampleRate;

		bool done;

		public OpenAlSound(uint source, bool looping, bool relative, WPos pos, float volume, int sampleRate, uint buffer)
			: this(source, looping, relative, pos, volume, sampleRate)
		{
			AL10.alSourcei(source, AL10.AL_BUFFER, (int)buffer);
			AL10.alSourcePlay(source);
		}

		protected OpenAlSound(uint source, bool looping, bool relative, WPos pos, float volume, int sampleRate)
		{
			Source = source;
			SampleRate = sampleRate;
			Volume = volume;

			AL10.alSourcef(source, AL10.AL_PITCH, 1f);
			AL10.alSource3f(source, AL10.AL_POSITION, pos.X, pos.Y, pos.Z);
			AL10.alSource3f(source, AL10.AL_VELOCITY, 0f, 0f, 0f);
			AL10.alSourcei(source, AL10.AL_LOOPING, looping ? 1 : 0);
			AL10.alSourcei(source, AL10.AL_SOURCE_RELATIVE, relative ? 1 : 0);

			AL10.alSourcef(source, AL10.AL_REFERENCE_DISTANCE, 6826);
			AL10.alSourcef(source, AL10.AL_MAX_DISTANCE, 136533);
		}

		internal virtual void UnbindSource()
		{
			done = true;
			Source = uint.MaxValue;
		}

		public float Volume
		{
			get
			{
				if (done)
					return float.NaN;

				AL10.alGetSourcef(Source, AL10.AL_GAIN, out var volume);
				return volume;
			}

			set
			{
				if (done)
					return;

				AL10.alSourcef(Source, AL10.AL_GAIN, value);
			}
		}

		public virtual float SeekPosition
		{
			get
			{
				if (done || SampleRate <= 0f)
					return float.NaN;

				AL10.alGetSourcei(Source, AL11.AL_SAMPLE_OFFSET, out var sampleOffset);
				return sampleOffset / SampleRate;
			}
		}

		public virtual bool Complete
		{
			get
			{
				if (done)
					return true;

				AL10.alGetSourcei(Source, AL10.AL_SOURCE_STATE, out var state);
				return state == AL10.AL_STOPPED;
			}
		}

		public void SetPosition(WPos pos)
		{
			if (done)
				return;

			AL10.alSource3f(Source, AL10.AL_POSITION, pos.X, pos.Y, pos.Z);
		}

		protected void StopSource()
		{
			if (done)
				return;

			AL10.alGetSourcei(Source, AL10.AL_SOURCE_STATE, out var state);
			if (state == AL10.AL_PLAYING || state == AL10.AL_PAUSED)
				AL10.alSourceStop(Source);
		}

		public virtual void Stop()
		{
			if (done)
				return;

			StopSource();
			AL10.alSourcei(Source, AL10.AL_BUFFER, 0);
		}

		public void SetLooping(bool looping)
		{
			if (done)
				return;

			AL10.alSourcei(Source, AL10.AL_LOOPING, looping ? AL10.AL_TRUE : AL10.AL_FALSE);
		}
	}

	sealed class OpenAlAsyncLoadSound : OpenAlSound
	{
		const int MaxPreallocatedStreamBytes = 128 * 1024 * 1024;

		// 4 bytes is frame-aligned for all supported formats (mono/stereo, 8/16-bit).
		static readonly byte[] SilentData = new byte[4];
		readonly Lock syncObject = new();
		readonly CancellationTokenSource cts = new();
		readonly Task playTask;
		bool isLoaded;
		bool isPaused;
		bool stopped;

		static async Task<(OpenAlSoundSource SoundSource, float LengthInSecs)> LoadSoundSourceAsync(
			Stream stream, int channels, int sampleBits, int sampleRate, CancellationToken token)
		{
			MemoryStream memoryStream;
			using (stream)
			{
				try
				{
					var cap = stream.Length;
					memoryStream = cap >= 0 && cap <= MaxPreallocatedStreamBytes ? new MemoryStream((int)cap) : new MemoryStream();
				}
				catch (NotSupportedException)
				{
					// Fallback for stream types that don't support Length.
					memoryStream = new MemoryStream();
				}

				await stream.CopyToAsync(memoryStream, 81920, token);
			}

			var data = memoryStream.GetBuffer();
			var dataLength = (int)memoryStream.Length;
			var bytesPerSecond = channels * (sampleBits / 8f) * sampleRate;
			var lengthInSecs = bytesPerSecond > 0f ? dataLength / bytesPerSecond : 0f;
			var soundSource = new OpenAlSoundSource(data, dataLength, channels, sampleBits, sampleRate);
			return (soundSource, lengthInSecs);
		}

		public OpenAlAsyncLoadSound(uint source, bool looping, bool relative, WPos pos, float volume, int channels, int sampleBits, int sampleRate, Stream stream)
			: base(source, looping, relative, pos, volume, sampleRate)
		{
			// Load a silent buffer into the source. Without this,
			// attempting to change the state (i.e. play/pause) the source fails on some systems.
			var frameBytes = Math.Clamp(channels * Math.Max(1, sampleBits / 8), 1, SilentData.Length);
			var silentSource = new OpenAlSoundSource(SilentData, frameBytes, channels, sampleBits, sampleRate);
			AL10.alSourcei(source, AL10.AL_BUFFER, (int)silentSource.Buffer);

			playTask = Task.Run(async () =>
			{
				var silentDisposed = false;
				try
				{
					// Decode in a separate async method so the temporary PCM MemoryStream is released
					// immediately after uploading to OpenAL rather than staying rooted for the whole track.
					var (soundSource, lengthInSecs) = await LoadSoundSourceAsync(stream, channels, sampleBits, sampleRate, cts.Token);
					try
					{
						lock (syncObject)
						{
							if (cts.IsCancellationRequested)
								return;

							// Need to stop the source before attaching the real input and deleting the silent one.
							AL10.alSourceStop(source);
							AL10.alSourcei(source, AL10.AL_BUFFER, (int)soundSource.Buffer);
							silentSource.Dispose();
							silentDisposed = true;
							isLoaded = true;

							if (!isPaused)
								AL10.alSourcePlay(source);
							else
								AL10.alSourceRewind(source);
						}

						while (!cts.IsCancellationRequested)
						{
							// Need to check seek before state. Otherwise, the music can stop after our state check at
							// which point the seek will be zero, meaning we'll wait the full track length before seeing it
							// has stopped.
							var currentSeek = SeekPosition;

							AL10.alGetSourcei(Source, AL10.AL_SOURCE_STATE, out var state);
							if (state == AL10.AL_STOPPED)
								break;

							try
							{
								// Wait until the track is due to complete, and at most 60 times a second to prevent a
								// busy-wait.
								var remaining = float.IsFinite(currentSeek) ? lengthInSecs - currentSeek : 1 / 60f;
								var delaySecs = Math.Clamp(remaining, 1 / 60f, 1.0f);
								await Task.Delay(TimeSpan.FromSeconds(delaySecs), cts.Token);
							}
							catch (OperationCanceledException)
							{
								// Sound was stopped early, allow normal cleanup to occur.
							}
						}
					}
					finally
					{
						lock (syncObject)
						{
							isLoaded = false;

							// Detach AL_BUFFER BEFORE deleting soundSource; OpenAL forbids deleting a buffer still bound to a source.
							AL10.alSourceStop(source);
							AL10.alSourcei(source, AL10.AL_BUFFER, 0);
							soundSource?.Dispose();
						}
					}
				}
				catch (OperationCanceledException)
				{
					// Sound was stopped early, normal cleanup happens in finally.
				}
				catch (Exception ex)
				{
					Log.Write("sound", $"Failed to stream audio: {ex.Message}");
				}
				finally
				{
					lock (syncObject)
					{
						isLoaded = false;
						AL10.alSourceStop(source);
						AL10.alSourcei(source, AL10.AL_BUFFER, 0);
						if (!silentDisposed)
						{
							silentSource.Dispose();
							silentDisposed = true;
						}
					}
				}
			});
		}

		internal override void UnbindSource()
		{
			Stop();
			base.UnbindSource();
		}

		public void SetPaused(bool paused)
		{
			lock (syncObject)
			{
				isPaused = paused;
				if (!isLoaded || stopped || cts.IsCancellationRequested)
					return;

				AL10.alGetSourcei(Source, AL10.AL_SOURCE_STATE, out var state);
				if (paused)
				{
					if (state == AL10.AL_PLAYING)
						AL10.alSourcePause(Source);
				}
				else if (state == AL10.AL_PAUSED || state == AL10.AL_INITIAL)
					AL10.alSourcePlay(Source);
			}
		}

		public override void Stop()
		{
			lock (syncObject)
			{
				if (stopped)
					return;

				stopped = true;
				StopSource();
				cts.Cancel();
			}

			try
			{
				playTask.Wait();
			}
			catch (AggregateException)
			{
			}
			finally
			{
				cts.Dispose();
			}
		}

		public override bool Complete => playTask.IsCompleted;
	}
}
