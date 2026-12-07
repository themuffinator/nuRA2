#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * Portions adapted from FFmpeg's Bink demuxer and Bink video decoder (LGPL v2.1+):
 *   Copyright (c) 2008-2011 Peter Ross <pross@xvid.org>
 *   Copyright (c) 2009 Konstantin Shishkov
 *   Copyright (c) 2009 Daniel Verkamp <daniel@drv.nu>
 *
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.IO;
using System.Numerics;
using OpenRA.Video;

namespace OpenRA.Mods.Cnc.FileFormats
{
	public readonly struct BinkAudioTrackInfo
	{
		public readonly int SampleRate;
		public readonly ushort Flags;
		public readonly uint TrackId;

		public bool UseDct => (Flags & 0x1000) != 0;
		public bool IsStereo => (Flags & 0x2000) != 0;
		public int Channels => IsStereo ? 2 : 1;

		public BinkAudioTrackInfo(int sampleRate, ushort flags, uint trackId)
		{
			SampleRate = sampleRate;
			Flags = flags;
			TrackId = trackId;
		}
	}

	public readonly struct BinkHeader
	{
		public readonly char Revision;
		public readonly long BaseOffset;
		public readonly uint FileSize;
		public readonly int FrameCount;
		public readonly uint LargestFrameSize;
		public readonly int Width;
		public readonly int Height;
		public readonly uint FpsNumerator;
		public readonly uint FpsDenominator;
		public readonly uint VideoFlags;
		public readonly BinkAudioTrackInfo[] AudioTracks;

		public double ExactFramerate => (double)FpsNumerator / FpsDenominator;
		public double DurationSeconds => FpsNumerator > 0 ? FrameCount * (double)FpsDenominator / FpsNumerator : 0;
		public bool HasAlpha => (VideoFlags & BinkVideo.FlagAlpha) != 0;
		public bool IsGrayscale => (VideoFlags & BinkVideo.FlagGray) != 0;

		public float PixelAspectRatio
		{
			get
			{
				return ((VideoFlags >> 28) & 0xF) switch
				{
					1 or 2 => 2.0f,
					3 => 0.5f,
					_ => 1.0f
				};
			}
		}

		public bool PreferScanlines
		{
			get
			{
				var scaleMode = (VideoFlags >> 28) & 0xF;
				return scaleMode == 2 || scaleMode == 5;
			}
		}

		public BinkHeader(
			char revision,
			long baseOffset,
			uint fileSize,
			int frameCount,
			uint largestFrameSize,
			int width,
			int height,
			uint fpsNumerator,
			uint fpsDenominator,
			uint videoFlags,
			BinkAudioTrackInfo[] audioTracks)
		{
			Revision = revision;
			BaseOffset = baseOffset;
			FileSize = fileSize;
			FrameCount = frameCount;
			LargestFrameSize = largestFrameSize;
			Width = width;
			Height = height;
			FpsNumerator = fpsNumerator;
			FpsDenominator = fpsDenominator;
			VideoFlags = videoFlags;
			AudioTracks = audioTracks;
		}
	}

	public sealed class BinkVideo : IVideo, IVideoMetadata, IDisposable
	{
		internal const uint FlagAlpha = 0x00100000;
		internal const uint FlagGray = 0x00020000;

		const int MaxWidth = 7680;
		const int MaxHeight = 4800;
		const int MaxFrames = 1000000;
		const int MaxAudioTracks = 256;
		const uint MaxPacketSize = 64 * 1024 * 1024;
		const int MaxInitialAudioBufferBytes = 16 * 1024 * 1024;
		const long MaxDecodedAudioBytes = 256 * 1024 * 1024;
		const int SmushBlockSize = 512;
		const int DcStartBits = 11;

		// Modern Bink bundle indices (BIKd - BIKk)
		const int SrcBlockTypes = 0;
		const int SrcSubBlockTypes = 1;
		const int SrcColors = 2;
		const int SrcPattern = 3;
		const int SrcXOff = 4;
		const int SrcYOff = 5;
		const int SrcIntraDc = 6;
		const int SrcInterDc = 7;
		const int SrcRun = 8;
		const int NumSrc = 9;

		// Legacy BIKb bundle indices
		const int BinkBSrcBlockTypes = 0;
		const int BinkBSrcColors = 1;
		const int BinkBSrcPattern = 2;
		const int BinkBSrcXOff = 3;
		const int BinkBSrcYOff = 4;
		const int BinkBSrcIntraDc = 5;
		const int BinkBSrcInterDc = 6;
		const int BinkBSrcIntraQ = 7;
		const int BinkBSrcInterQ = 8;
		const int BinkBSrcInterCoefs = 9;
		const int BinkBNumSrc = 10;

		// Block types (modern Bink)
		const int SkipBlock = 0;
		const int ScaledBlock = 1;
		const int MotionBlock = 2;
		const int RunBlock = 3;
		const int ResidueBlock = 4;
		const int IntraBlock = 5;
		const int FillBlock = 6;
		const int InterBlock = 7;
		const int PatternBlock = 8;
		const int RawBlock = 9;

		struct BinkTree
		{
			public int VlcNum;
			public byte[] Syms;
		}

		sealed class Bundle
		{
			public int Len;
			public BinkTree Tree;
			public short[] Data;
			public int CurDec;
			public int CurPtr;
			public bool Done;
		}

		public BinkHeader Header { get; }

		public ushort FrameCount => (ushort)Math.Min(Header.FrameCount, ushort.MaxValue);
		public byte Framerate => (byte)Math.Clamp((int)Math.Round(Header.ExactFramerate), 1, byte.MaxValue);
		public ushort Width => (ushort)Header.Width;
		public ushort Height => (ushort)Header.Height;

		public int TotalFrames => Header.FrameCount;
		public double ExactFramerate => Header.ExactFramerate;
		public float PixelAspectRatio => Header.PixelAspectRatio;
		public bool PreferScanlines => Header.PreferScanlines;
		public bool UseSubDataUpload { get; }

		/// <summary>
		/// Enables motion- and comb-adaptive deinterlacing when converting decoded YUV frames to BGRA.
		/// Retail Red Alert 2 (640x480i) and Yuri's Revenge (800x600 scaled from 480i) live-action FMVs
		/// contain baked-in interlaced combing on moving subjects while static detail, progressive CGI,
		/// and UI animations remain untouched.
		/// </summary>
		public bool Deinterlace
		{
			get => deinterlace;
			set
			{
				if (deinterlace == value)
					return;

				deinterlace = value;
				bgraDirty = true;
			}
		}

		public byte[] CurrentFrameData
		{
			get
			{
				if (bgraDirty && !disposed)
				{
					if (deinterlace && Header.Height >= 5 && Header.Width >= 3)
					{
						EnsureDeinterlaceBuffers();
						var chromaWidth = (Header.Width + 1) >> 1;
						var prevY = decodedFrameNumber > 1 && version != 'b' ? previousPlanes[0] : null;
						BinkDsp.DeinterlaceYuv420(
							currentPlanes[0], planeStrides[0],
							prevY, planeStrides[0],
							currentPlanes[1], currentPlanes[2], planeStrides[1],
							deinterlacedY, Header.Width,
							deinterlacedU, deinterlacedV, chromaWidth,
							Header.Width, Header.Height,
							deinterlaceScratch);
						BinkDsp.ConvertYuv420ToBgra(
							deinterlacedY, Header.Width,
							deinterlacedU, deinterlacedV, chromaWidth,
							hasAlpha ? currentPlanes[3] : null, planeStrides[3],
							bgraFrameData, bgraStridePixels,
							Header.Width, Header.Height,
							fullRangeColor);
					}
					else
					{
						BinkDsp.ConvertYuv420ToBgra(
							currentPlanes[0], planeStrides[0],
							currentPlanes[1], currentPlanes[2], planeStrides[1],
							hasAlpha ? currentPlanes[3] : null, planeStrides[3],
							bgraFrameData, bgraStridePixels,
							Header.Width, Header.Height,
							fullRangeColor);
					}

					bgraDirty = false;
				}

				return bgraFrameData;
			}
		}

		public int CurrentFrameIndex { get; private set; }

		public bool HasAudio => selectedAudioTrack >= 0 && selectedAudioTrack < Header.AudioTracks.Length;
		public int AudioChannels => HasAudio ? Header.AudioTracks[selectedAudioTrack].Channels : 0;
		public int SampleBits => HasAudio ? 16 : 0;
		public int SampleRate => HasAudio ? Header.AudioTracks[selectedAudioTrack].SampleRate : 0;
		public int AudioTrackCount => Header.AudioTracks.Length;

		public byte[] AudioData
		{
			get
			{
				if (!HasAudio)
					return [];

				cachedAudioData ??= DecodeAudioTrack(selectedAudioTrack);
				return cachedAudioData;
			}
		}

		readonly Stream stream;
		readonly byte[] bgraFrameData;
		readonly int bgraStridePixels;
		readonly char version;
		readonly bool hasAlpha;
		readonly bool swapPlanes;
		readonly bool fullRangeColor;
		readonly uint[] frameOffsets;
		readonly uint[] frameSizes;
		bool deinterlace = true;
		bool bgraDirty;
		byte[] deinterlacedY;
		byte[] deinterlacedU;
		byte[] deinterlacedV;
		BinkDsp.DeinterlaceScratch deinterlaceScratch;

		// Decoded YUV(A) planes: 0=Y, 1=U, 2=V, 3=A
		readonly int[] planeStrides = new int[4];
		readonly byte[][] currentPlanes = new byte[4][];
		readonly byte[][] previousPlanes = new byte[4][];
		bool hasPreviousFrame;
		int decodedFrameNumber;

		// Reusable decoding scratch buffers
		readonly Bundle[] bundles = new Bundle[BinkBNumSrc];
		readonly BinkTree[] colHigh = new BinkTree[16];
		int colLastVal;
		byte[] packetBuffer;
		readonly int[] dctBlock = new int[64];
		readonly int[] idctTemp = new int[64];
		readonly int[] coefIdx = new int[64];
		readonly int[] coefList = new int[128];
		readonly int[] modeList = new int[128];
		readonly int[] nzCoeff = new int[64];
		readonly short[] residueBlock = new short[64];
		readonly byte[] scaledBlockBuf = new byte[64];
		readonly byte[] overlapScratch = new byte[64];
		readonly int[] coordMap = new int[64];
		readonly byte[] treeTmp1 = new byte[16];
		readonly byte[] treeTmp2 = new byte[16];

		int selectedAudioTrack;
		byte[] cachedAudioData;
		bool disposed;

		public static bool IsSupportedBink1Revision(byte rev)
		{
			return rev is (byte)'b' or (byte)'d' or (byte)'f' or (byte)'g' or (byte)'h' or (byte)'i' or (byte)'k';
		}

		public static bool TryReadHeader(Stream s, out BinkHeader header)
		{
			header = default;
			if (s == null || !s.CanSeek)
				return false;

			var originalPos = s.Position;
			try
			{
				if (s.Length - originalPos < 44)
					return false;

				Span<byte> tag = stackalloc byte[4];
				var baseOffset = originalPos;
				if (!ReadExact(s, tag))
					return false;

				if (tag[0] == 'S' && tag[1] == 'M' && tag[2] == 'U' && tag[3] == 'S')
				{
					var found = false;
					while (baseOffset + SmushBlockSize + 44 <= s.Length)
					{
						baseOffset += SmushBlockSize;
						s.Seek(baseOffset, SeekOrigin.Begin);
						if (!ReadExact(s, tag))
							return false;

						if (tag[0] == 'B' && tag[1] == 'I' && tag[2] == 'K')
						{
							found = true;
							break;
						}
					}

					if (!found)
						return false;
				}

				if (tag[0] != 'B' || tag[1] != 'I' || tag[2] != 'K' || !IsSupportedBink1Revision(tag[3]))
					return false;

				var revision = (char)tag[3];
				Span<byte> hdr = stackalloc byte[40];
				if (!ReadExact(s, hdr))
					return false;

				var fileSize = (uint)Math.Min(BitConverter.ToUInt32(hdr[..4]) + 8L, uint.MaxValue);
				var numFrames = BitConverter.ToUInt32(hdr[4..8]);
				var largestFrame = BitConverter.ToUInt32(hdr[8..12]);
				var width = BitConverter.ToUInt32(hdr[16..20]);
				var height = BitConverter.ToUInt32(hdr[20..24]);
				var fpsNum = BitConverter.ToUInt32(hdr[24..28]);
				var fpsDen = BitConverter.ToUInt32(hdr[28..32]);
				var videoFlags = BitConverter.ToUInt32(hdr[32..36]);
				var numAudioTracks = BitConverter.ToUInt32(hdr[36..40]);

				if (numFrames == 0 || numFrames > MaxFrames)
					return false;
				if (width == 0 || width > MaxWidth || height == 0 || height > MaxHeight)
					return false;
				if (fpsNum == 0 || fpsDen == 0)
					return false;
				if (numAudioTracks > MaxAudioTracks)
					return false;

				if (revision == 'k')
				{
					if (s.Position + 4 > s.Length)
						return false;
					s.Seek(4, SeekOrigin.Current);
				}

				var tracks = Array.Empty<BinkAudioTrackInfo>();
				if (numAudioTracks > 0)
				{
					var trackHeaderBytes = numAudioTracks * 12L;
					if (s.Position + trackHeaderBytes > s.Length)
						return false;

					// Skip max decoded size array (4 bytes per track)
					s.Seek(numAudioTracks * 4L, SeekOrigin.Current);

					var sampleRates = new ushort[numAudioTracks];
					var audioFlags = new ushort[numAudioTracks];
					Span<byte> entry = stackalloc byte[4];
					for (var i = 0; i < numAudioTracks; i++)
					{
						if (!ReadExact(s, entry))
							return false;
						sampleRates[i] = BitConverter.ToUInt16(entry[..2]);
						audioFlags[i] = BitConverter.ToUInt16(entry[2..4]);
						if (sampleRates[i] == 0)
							return false;
					}

					tracks = new BinkAudioTrackInfo[numAudioTracks];
					for (var i = 0; i < numAudioTracks; i++)
					{
						if (!ReadExact(s, entry))
							return false;
						var trackId = BitConverter.ToUInt32(entry);
						tracks[i] = new BinkAudioTrackInfo(sampleRates[i], audioFlags[i], trackId);
					}
				}

				// Verify frame index table fits in stream
				if (s.Position + (long)numFrames * 4 > s.Length)
					return false;

				header = new BinkHeader(
					revision,
					baseOffset,
					fileSize,
					(int)numFrames,
					largestFrame,
					(int)width,
					(int)height,
					fpsNum,
					fpsDen,
					videoFlags,
					tracks);
				return true;
			}
			finally
			{
				s.Position = originalPos;
			}
		}

		public BinkVideo(Stream stream, bool useFramePadding)
			: this(stream, useFramePadding, ReadHeaderOrThrow(stream))
		{
		}

		static BinkHeader ReadHeaderOrThrow(Stream stream)
		{
			ArgumentNullException.ThrowIfNull(stream);
			if (!TryReadHeader(stream, out var header))
				throw new InvalidDataException("Stream is not a supported Bink 1 video.");

			return header;
		}

		internal BinkVideo(Stream stream, bool useFramePadding, BinkHeader header)
		{
			this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
			UseSubDataUpload = useFramePadding;

			Header = header;
			version = header.Revision;
			hasAlpha = header.HasAlpha;
			swapPlanes = version >= 'h';
			fullRangeColor = version == 'k';
			selectedAudioTrack = header.AudioTracks.Length > 0 ? 0 : -1;

			// Seek to frame index table
			var indexTablePos = header.BaseOffset + 44 + (version == 'k' ? 4 : 0) + header.AudioTracks.Length * 12L;
			stream.Seek(indexTablePos, SeekOrigin.Begin);

			var count = header.FrameCount;
			frameOffsets = new uint[count];
			frameSizes = new uint[count];

			var indexTableEnd = indexTablePos - header.BaseOffset + count * 4L;
			var maxFilePos = Math.Min(header.FileSize, stream.Length - header.BaseOffset);
			if (maxFilePos < indexTableEnd)
				throw new InvalidDataException("Invalid Bink file length.");

			var nextPos = stream.ReadUInt32();
			var firstPos = (long)(nextPos & ~1u);
			var hasEndSentinel = firstPos >= indexTableEnd + 4L && indexTablePos + (count + 1L) * 4L <= stream.Length;
			uint maxPacketSize = 0;
			for (var i = 0; i < count; i++)
			{
				var pos = (long)(nextPos & ~1u);
				if (pos < indexTableEnd || pos > maxFilePos)
					throw new InvalidDataException($"Invalid Bink frame index table at frame {i}.");

				long endPos;
				if (i == count - 1)
				{
					endPos = maxFilePos;
					if (hasEndSentinel)
					{
						var sentinel = (long)(stream.ReadUInt32() & ~1u);
						if (sentinel >= pos && sentinel <= maxFilePos)
							endPos = sentinel;
					}
				}
				else
				{
					nextPos = stream.ReadUInt32();
					endPos = Math.Min(nextPos & ~1u, maxFilePos);
				}

				if (endPos < pos)
					throw new InvalidDataException($"Invalid Bink frame index table at frame {i}.");

				var frameSize = endPos - pos;
				if (frameSize > MaxPacketSize)
					throw new InvalidDataException($"Bink frame {i} exceeds maximum supported packet size.");

				frameOffsets[i] = (uint)pos;
				frameSizes[i] = (uint)frameSize;
				if (frameSizes[i] > maxPacketSize)
					maxPacketSize = frameSizes[i];
			}

			packetBuffer = new byte[Math.Max((int)maxPacketSize, 64)];

			// Allocate Y, U, V (and optional A) planes with 16-pixel alignment so 16x16 SCALED_BLOCK
			// writes on odd block counts (e.g. 800x600, 140x110, 632x570) always stay safely in-bounds.
			var lumaBw = (header.Width + 7) >> 3;
			var lumaBh = (header.Height + 7) >> 3;
			var chromaBw = (header.Width + 15) >> 4;
			var chromaBh = (header.Height + 15) >> 4;

			var lumaStride = ((lumaBw + 1) & ~1) * 8;
			var lumaAllocH = ((lumaBh + 1) & ~1) * 8;
			var chromaStride = ((chromaBw + 1) & ~1) * 8;
			var chromaAllocH = ((chromaBh + 1) & ~1) * 8;

			planeStrides[0] = lumaStride;
			planeStrides[1] = chromaStride;
			planeStrides[2] = chromaStride;
			planeStrides[3] = lumaStride;

			currentPlanes[0] = new byte[lumaStride * lumaAllocH];
			previousPlanes[0] = new byte[lumaStride * lumaAllocH];
			currentPlanes[1] = new byte[chromaStride * chromaAllocH];
			previousPlanes[1] = new byte[chromaStride * chromaAllocH];
			currentPlanes[2] = new byte[chromaStride * chromaAllocH];
			previousPlanes[2] = new byte[chromaStride * chromaAllocH];
			if (hasAlpha)
			{
				currentPlanes[3] = new byte[lumaStride * lumaAllocH];
				previousPlanes[3] = new byte[lumaStride * lumaAllocH];
			}

			// Allocate bundle buffers sized to each bundle's maximum single-chunk count (1 << Len)
			// because CheckReadBundleCount resets CurDec/CurPtr once the prior chunk is consumed.
			if (version == 'b')
			{
				const int BinkBBundleCapacity = 1 << 13;
				for (var i = 0; i < BinkBNumSrc; i++)
				{
					bundles[i] = new Bundle
					{
						Data = new short[BinkBBundleCapacity],
						Tree = new BinkTree { Syms = new byte[16] }
					};
				}
			}
			else
			{
				for (var i = 0; i < NumSrc; i++)
				{
					bundles[i] = new Bundle
					{
						Tree = new BinkTree { Syms = new byte[16] }
					};
				}

				InitLengths(Math.Max(header.Width, 8), lumaBw);
				for (var i = 0; i < NumSrc; i++)
					bundles[i].Data = new short[1 << bundles[i].Len];
			}

			for (var i = 0; i < 16; i++)
				colHigh[i] = new BinkTree { Syms = new byte[16] };

			if (useFramePadding)
			{
				bgraStridePixels = Exts.NextPowerOf2(header.Width);
				var textureHeight = Exts.NextPowerOf2(header.Height);
				bgraFrameData = new byte[bgraStridePixels * textureHeight * 4];
			}
			else
			{
				bgraStridePixels = header.Width;
				bgraFrameData = new byte[header.Width * header.Height * 4];
			}

			Reset();
		}

		public void SelectAudioTrack(int trackIndex)
		{
			if (trackIndex < -1 || trackIndex >= Header.AudioTracks.Length)
				throw new ArgumentOutOfRangeException(nameof(trackIndex));

			if (selectedAudioTrack == trackIndex)
				return;

			selectedAudioTrack = trackIndex;
			cachedAudioData = null;
		}

		public void Reset()
		{
			ObjectDisposedException.ThrowIf(disposed, this);

			CurrentFrameIndex = 0;
			decodedFrameNumber = 0;
			hasPreviousFrame = false;

			Array.Clear(currentPlanes[0], 0, currentPlanes[0].Length);
			Array.Clear(previousPlanes[0], 0, previousPlanes[0].Length);
			Array.Fill(currentPlanes[1], (byte)128);
			Array.Fill(previousPlanes[1], (byte)128);
			Array.Fill(currentPlanes[2], (byte)128);
			Array.Fill(previousPlanes[2], (byte)128);
			if (hasAlpha)
			{
				Array.Fill(currentPlanes[3], (byte)255);
				Array.Fill(previousPlanes[3], (byte)255);
			}

			bgraDirty = true;
			DecodeCurrentFrame();
		}

		public void AdvanceFrame()
		{
			ObjectDisposedException.ThrowIf(disposed, this);

			CurrentFrameIndex++;
			if (CurrentFrameIndex < Header.FrameCount)
				DecodeCurrentFrame();
		}

		void EnsureDeinterlaceBuffers()
		{
			if (deinterlacedY != null)
				return;

			var chromaWidth = (Header.Width + 1) >> 1;
			var chromaHeight = (Header.Height + 1) >> 1;
			deinterlacedY = new byte[Header.Width * Header.Height];
			deinterlacedU = new byte[chromaWidth * chromaHeight];
			deinterlacedV = new byte[chromaWidth * chromaHeight];
			deinterlaceScratch = new BinkDsp.DeinterlaceScratch(Header.Width);
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;
			cachedAudioData = null;
			stream.Dispose();
		}

		byte[] DecodeAudioTrack(int trackIndex)
		{
			ObjectDisposedException.ThrowIf(disposed, this);

			var track = Header.AudioTracks[trackIndex];
			if (track.SampleRate <= 0)
				return [];

			var decoder = new BinkAudioDecoder(track.SampleRate, track.Channels, track.UseDct, version);
			var estimatedBytes = (int)Math.Min(
				Math.Max(Header.DurationSeconds * track.SampleRate * track.Channels * 2, 4096),
				MaxInitialAudioBufferBytes);
			using var pcm = new MemoryStream(estimatedBytes);

			var trackCount = Header.AudioTracks.Length;
			var frameCount = Header.FrameCount;
			var savedPos = stream.Position;

			try
			{
				for (var f = 0; f < frameCount && pcm.Length < MaxDecodedAudioBytes; f++)
				{
					var frameStart = Header.BaseOffset + frameOffsets[f];
					var remain = frameSizes[f];
					stream.Seek(frameStart, SeekOrigin.Begin);

					for (var t = 0; t < trackCount; t++)
					{
						if (remain < 4)
							break;

						var audioSize = stream.ReadUInt32();
						remain -= 4;
						if (audioSize > remain || audioSize > MaxPacketSize)
							break;

						if (t == trackIndex && audioSize >= 4)
						{
							if (packetBuffer.Length < audioSize)
								packetBuffer = new byte[audioSize];

							var toRead = (int)audioSize;
							if (!ReadExact(stream, packetBuffer.AsSpan(0, toRead)))
								break;

							decoder.DecodePacket(packetBuffer.AsSpan(0, toRead), pcm);
							if (pcm.Length >= MaxDecodedAudioBytes)
								break;
						}
						else if (audioSize > 0)
						{
							stream.Seek(audioSize, SeekOrigin.Current);
						}

						remain -= audioSize;
					}
				}
			}
			finally
			{
				stream.Position = savedPos;
			}

			return pcm.ToArray();
		}

		void DecodeCurrentFrame()
		{
			var frameIndex = CurrentFrameIndex;
			if (frameIndex < 0 || frameIndex >= Header.FrameCount)
				return;

			var frameSize = (int)frameSizes[frameIndex];
			if (frameSize <= 0)
				return;

			stream.Seek(Header.BaseOffset + frameOffsets[frameIndex], SeekOrigin.Begin);

			// Skip interleaved audio packets in this frame
			var remain = frameSize;
			var trackCount = Header.AudioTracks.Length;
			for (var t = 0; t < trackCount; t++)
			{
				if (remain < 4)
					return;

				var audioSize = stream.ReadUInt32();
				remain -= 4;
				if (audioSize > (uint)remain)
					return;

				if (audioSize > 0)
					stream.Seek(audioSize, SeekOrigin.Current);

				remain -= (int)audioSize;
			}

			if (remain > 0)
			{
				if (packetBuffer.Length < remain)
					packetBuffer = new byte[remain];

				if (!ReadExact(stream, packetBuffer.AsSpan(0, remain)))
					return;

				DecodeVideoPacket(packetBuffer.AsSpan(0, remain));
				bgraDirty = true;
			}
		}

		void DecodeVideoPacket(ReadOnlySpan<byte> videoPacket)
		{
			var br = new BinkBitReader(videoPacket);

			if (version == 'b')
			{
				// BIKb decodes in-place onto the previous frame buffer.
				decodedFrameNumber++;
				if (hasAlpha)
					DecodePlaneBinkB(ref br, 3, decodedFrameNumber == 1, false);

				for (var plane = 0; plane < 3; plane++)
				{
					var planeIdx = (plane == 0 || !swapPlanes) ? plane : (plane ^ 3);
					if (!DecodePlaneBinkB(ref br, planeIdx, decodedFrameNumber == 1, plane != 0))
						break;

					if (br.BitsLeft <= 0)
						break;
				}

				hasPreviousFrame = true;
				return;
			}

			var planeCount = hasAlpha ? 4 : 3;
			if (hasPreviousFrame)
			{
				for (var p = 0; p < planeCount; p++)
					(previousPlanes[p], currentPlanes[p]) = (currentPlanes[p], previousPlanes[p]);
			}

			if (hasAlpha)
			{
				if (version >= 'i')
					br.SkipBits(32);

				if (!DecodePlane(ref br, 3, false))
					return;
			}

			if (version >= 'i')
				br.SkipBits(32);

			decodedFrameNumber++;

			for (var plane = 0; plane < 3; plane++)
			{
				var planeIdx = (plane == 0 || !swapPlanes) ? plane : (plane ^ 3);
				if (!DecodePlane(ref br, planeIdx, plane != 0))
					break;

				if (br.BitsLeft <= 0)
					break;
			}

			hasPreviousFrame = true;
		}

		void InitLengths(int width, int bw)
		{
			var alignedWidth = (width + 7) & ~7;
			var blockLen = BitOperations.Log2((uint)((alignedWidth >> 3) + 511)) + 1;
			bundles[SrcBlockTypes].Len = blockLen;
			bundles[SrcSubBlockTypes].Len = BitOperations.Log2((uint)((alignedWidth >> 4) + 511)) + 1;
			bundles[SrcColors].Len = BitOperations.Log2((uint)(bw * 64 + 511)) + 1;
			bundles[SrcIntraDc].Len = blockLen;
			bundles[SrcInterDc].Len = blockLen;
			bundles[SrcXOff].Len = blockLen;
			bundles[SrcYOff].Len = blockLen;
			bundles[SrcPattern].Len = BitOperations.Log2((uint)((bw << 3) + 511)) + 1;
			bundles[SrcRun].Len = BitOperations.Log2((uint)(bw * 48 + 511)) + 1;
		}

		static void MergeLists(ref BinkBitReader br, byte[] dst, int dstOff, byte[] src, int srcOff, int size)
		{
			var i1 = srcOff;
			var i2 = srcOff + size;
			var rem1 = size;
			var rem2 = size;

			do
			{
				if (br.ReadBit() == 0)
				{
					dst[dstOff++] = src[i1++];
					rem1--;
				}
				else
				{
					dst[dstOff++] = src[i2++];
					rem2--;
				}
			}
			while (rem1 > 0 && rem2 > 0);

			while (rem1-- > 0)
				dst[dstOff++] = src[i1++];
			while (rem2-- > 0)
				dst[dstOff++] = src[i2++];
		}

		bool ReadTree(ref BinkBitReader br, ref BinkTree tree)
		{
			if (br.BitsLeft < 4)
				return false;

			tree.VlcNum = br.ReadBits(4);
			if (tree.VlcNum == 0)
			{
				for (byte i = 0; i < 16; i++)
					tree.Syms[i] = i;
				return true;
			}

			if (br.ReadBit() != 0)
			{
				Array.Clear(treeTmp1, 0, 16);
				var len = br.ReadBits(3);
				for (var i = 0; i <= len; i++)
				{
					var sym = (byte)br.ReadBits(4);
					tree.Syms[i] = sym;
					treeTmp1[sym] = 1;
				}

				for (byte i = 0; i < 16 && len < 15; i++)
					if (treeTmp1[i] == 0)
						tree.Syms[++len] = i;
			}
			else
			{
				var len = br.ReadBits(2);
				var inBuf = treeTmp1;
				var outBuf = treeTmp2;
				for (byte i = 0; i < 16; i++)
					inBuf[i] = i;

				for (var i = 0; i <= len; i++)
				{
					var size = 1 << i;
					var step = size << 1;
					for (var t = 0; t < 16; t += step)
						MergeLists(ref br, outBuf, t, inBuf, t, size);

					(inBuf, outBuf) = (outBuf, inBuf);
				}

				Array.Copy(inBuf, tree.Syms, 16);
			}

			return true;
		}

		static byte GetHuff(ref BinkBitReader br, in BinkTree tree)
		{
			var vlcNum = tree.VlcNum;
			var peek = br.PeekBits(BinkData.VlcMaxBits[vlcNum]);
			var entry = BinkData.VlcTables[vlcNum][peek];
			br.SkipBits(entry.Length);
			return tree.Syms[entry.Symbol];
		}

		bool ReadBundleHeaders(ref BinkBitReader br, int bundleNum)
		{
			if (bundleNum == SrcColors)
			{
				for (var i = 0; i < 16; i++)
				{
					if (!ReadTree(ref br, ref colHigh[i]))
						return false;
				}

				colLastVal = 0;
			}

			if (bundleNum != SrcIntraDc && bundleNum != SrcInterDc && !ReadTree(ref br, ref bundles[bundleNum].Tree))
				return false;

			var b = bundles[bundleNum];
			b.CurDec = 0;
			b.CurPtr = 0;
			b.Done = false;
			return true;
		}

		static bool CheckReadBundleCount(ref BinkBitReader br, Bundle b, bool xorBikk, out int count)
		{
			count = 0;
			if (b.Done || b.CurDec > b.CurPtr)
				return false;

			b.CurDec = 0;
			b.CurPtr = 0;
			if (br.BitsLeft < b.Len)
			{
				b.Done = true;
				return false;
			}

			count = br.ReadBits(b.Len);
			if (xorBikk)
				count ^= 0xBB;

			if (count == 0)
			{
				b.Done = true;
				return false;
			}

			return true;
		}

		static bool ReadRuns(ref BinkBitReader br, Bundle b)
		{
			if (!CheckReadBundleCount(ref br, b, false, out var count))
				return true;

			var decEnd = b.CurDec + count;
			if (decEnd > b.Data.Length || br.BitsLeft < 1)
				return false;

			if (br.ReadBit() != 0)
			{
				var v = (short)br.ReadBits(4);
				b.Data.AsSpan(b.CurDec, count).Fill(v);
				b.CurDec = decEnd;
			}
			else
			{
				while (b.CurDec < decEnd)
				{
					if (br.BitsLeft <= 0)
						return false;

					b.Data[b.CurDec++] = GetHuff(ref br, in b.Tree);
				}
			}

			return true;
		}

		static bool ReadMotionValues(ref BinkBitReader br, Bundle b)
		{
			if (!CheckReadBundleCount(ref br, b, false, out var count))
				return true;

			var decEnd = b.CurDec + count;
			if (decEnd > b.Data.Length || br.BitsLeft < 1)
				return false;

			if (br.ReadBit() != 0)
			{
				var v = br.ReadBits(4);
				if (v != 0)
				{
					var sign = -br.ReadBit();
					v = (v ^ sign) - sign;
				}

				b.Data.AsSpan(b.CurDec, count).Fill((short)v);
				b.CurDec = decEnd;
			}
			else
			{
				while (b.CurDec < decEnd)
				{
					if (br.BitsLeft <= 0)
						return false;

					int v = GetHuff(ref br, in b.Tree);
					if (v != 0)
					{
						var sign = -br.ReadBit();
						v = (v ^ sign) - sign;
					}

					b.Data[b.CurDec++] = (short)v;
				}
			}

			return true;
		}

		bool ReadBlockTypes(ref BinkBitReader br, Bundle b)
		{
			if (!CheckReadBundleCount(ref br, b, version == 'k', out var count))
				return true;

			var decEnd = b.CurDec + count;
			if (decEnd > b.Data.Length || br.BitsLeft < 1)
				return false;

			if (br.ReadBit() != 0)
			{
				var v = (short)br.ReadBits(4);
				b.Data.AsSpan(b.CurDec, count).Fill(v);
				b.CurDec = decEnd;
			}
			else
			{
				short last = 0;
				while (b.CurDec < decEnd)
				{
					if (br.BitsLeft <= 0)
						return false;

					var v = GetHuff(ref br, in b.Tree);
					if (v < 12)
					{
						last = v;
						b.Data[b.CurDec++] = v;
					}
					else
					{
						int run = BinkData.RleLens[v - 12];
						if (decEnd - b.CurDec < run)
							return false;

						b.Data.AsSpan(b.CurDec, run).Fill(last);
						b.CurDec += run;
					}
				}
			}

			return true;
		}

		static bool ReadPatterns(ref BinkBitReader br, Bundle b)
		{
			if (!CheckReadBundleCount(ref br, b, false, out var count))
				return true;

			var decEnd = b.CurDec + count;
			if (decEnd > b.Data.Length)
				return false;

			while (b.CurDec < decEnd)
			{
				if (br.BitsLeft < 2)
					return false;

				int v = GetHuff(ref br, in b.Tree);
				v |= GetHuff(ref br, in b.Tree) << 4;
				b.Data[b.CurDec++] = (short)v;
			}

			return true;
		}

		bool ReadColors(ref BinkBitReader br, Bundle b)
		{
			if (!CheckReadBundleCount(ref br, b, false, out var count))
				return true;

			var decEnd = b.CurDec + count;
			if (decEnd > b.Data.Length || br.BitsLeft < 1)
				return false;

			if (br.ReadBit() != 0)
			{
				colLastVal = GetHuff(ref br, in colHigh[colLastVal]);
				var v = (colLastVal << 4) | GetHuff(ref br, in b.Tree);
				if (version < 'i')
				{
					var sign = (sbyte)v >> 7;
					v = ((v & 0x7F) ^ sign) - sign;
					v = (v + 0x80) & 0xFF;
				}

				b.Data.AsSpan(b.CurDec, count).Fill((short)v);
				b.CurDec = decEnd;
			}
			else
			{
				while (b.CurDec < decEnd)
				{
					if (br.BitsLeft < 2)
						return false;

					colLastVal = GetHuff(ref br, in colHigh[colLastVal]);
					var v = (colLastVal << 4) | GetHuff(ref br, in b.Tree);
					if (version < 'i')
					{
						var sign = (sbyte)v >> 7;
						v = ((v & 0x7F) ^ sign) - sign;
						v = (v + 0x80) & 0xFF;
					}

					b.Data[b.CurDec++] = (short)v;
				}
			}

			return true;
		}

		static bool ReadDcs(ref BinkBitReader br, Bundle b, int startBits, bool hasSign)
		{
			if (!CheckReadBundleCount(ref br, b, false, out var len))
				return true;

			var firstBits = startBits - (hasSign ? 1 : 0);
			if (br.BitsLeft < firstBits)
				return false;

			var v = br.ReadBits(firstBits);
			if (v != 0 && hasSign)
			{
				var sign = -br.ReadBit();
				v = (v ^ sign) - sign;
			}

			if (b.CurDec >= b.Data.Length)
				return false;

			b.Data[b.CurDec++] = (short)v;
			len--;

			for (var i = 0; i < len; i += 8)
			{
				var len2 = Math.Min(len - i, 8);
				if (b.CurDec + len2 > b.Data.Length || br.BitsLeft < 4)
					return false;

				var bsize = br.ReadBits(4);
				if (bsize != 0)
				{
					for (var j = 0; j < len2; j++)
					{
						if (br.BitsLeft < bsize)
							return false;

						var v2 = br.ReadBits(bsize);
						if (v2 != 0)
						{
							var sign = -br.ReadBit();
							v2 = (v2 ^ sign) - sign;
						}

						v += v2;
						if (v < short.MinValue || v > short.MaxValue)
							return false;

						b.Data[b.CurDec++] = (short)v;
					}
				}
				else
				{
					for (var j = 0; j < len2; j++)
						b.Data[b.CurDec++] = (short)v;
				}
			}

			return true;
		}

		int GetValue(int bundleNum)
		{
			var b = bundles[bundleNum];
			if (b.CurPtr >= b.CurDec)
				return 0;

			return b.Data[b.CurPtr++];
		}

		int ReadDctCoeffs(ref BinkBitReader br, int q, out int coefCount)
		{
			coefCount = 0;
			if (br.BitsLeft < 4)
				return -1;

			var listStart = 64;
			var listEnd = 64;

			coefList[listEnd] = 4;
			modeList[listEnd++] = 0;
			coefList[listEnd] = 24;
			modeList[listEnd++] = 0;
			coefList[listEnd] = 44;
			modeList[listEnd++] = 0;
			coefList[listEnd] = 1;
			modeList[listEnd++] = 3;
			coefList[listEnd] = 2;
			modeList[listEnd++] = 3;
			coefList[listEnd] = 3;
			modeList[listEnd++] = 3;

			var scan = BinkData.Scan;
			for (var bits = br.ReadBits(4) - 1; bits >= 0; bits--)
			{
				var listPos = listStart;
				while (listPos < listEnd)
				{
					if ((modeList[listPos] | coefList[listPos]) == 0 || br.ReadBit() == 0)
					{
						listPos++;
						continue;
					}

					var ccoef = coefList[listPos];
					var mode = modeList[listPos];
					switch (mode)
					{
						case 0:
							coefList[listPos] = ccoef + 4;
							modeList[listPos] = 1;
							goto case 2;

						case 2:
							if (mode == 2)
							{
								coefList[listPos] = 0;
								modeList[listPos++] = 0;
							}

							for (var i = 0; i < 4; i++, ccoef++)
							{
								if (br.ReadBit() != 0)
								{
									coefList[--listStart] = ccoef;
									modeList[listStart] = 3;
								}
								else
								{
									int t;
									if (bits == 0)
										t = 1 - (br.ReadBit() << 1);
									else
									{
										t = br.ReadBits(bits) | (1 << bits);
										var sign = -br.ReadBit();
										t = (t ^ sign) - sign;
									}

									dctBlock[scan[ccoef]] = t;
									coefIdx[coefCount++] = ccoef;
								}
							}

							break;

						case 1:
							modeList[listPos] = 2;
							for (var i = 0; i < 3; i++)
							{
								ccoef += 4;
								coefList[listEnd] = ccoef;
								modeList[listEnd++] = 2;
							}

							break;

						case 3:
						{
							int t;
							if (bits == 0)
								t = 1 - (br.ReadBit() << 1);
							else
							{
								t = br.ReadBits(bits) | (1 << bits);
								var sign = -br.ReadBit();
								t = (t ^ sign) - sign;
							}

							dctBlock[scan[ccoef]] = t;
							coefIdx[coefCount++] = ccoef;
							coefList[listPos] = 0;
							modeList[listPos++] = 0;
							break;
						}
					}
				}
			}

			int quantIdx;
			if (q == -1)
				quantIdx = br.ReadBits(4);
			else
			{
				quantIdx = q;
				if ((uint)quantIdx > 15u)
					return -1;
			}

			return quantIdx;
		}

		void UnquantizeDctCoeffs(uint[] quant, int coefCount)
		{
			var scan = BinkData.Scan;
			dctBlock[0] = unchecked((int)((uint)dctBlock[0] * quant[0])) >> 11;
			for (var i = 0; i < coefCount; i++)
			{
				var idx = coefIdx[i];
				var pos = scan[idx];
				dctBlock[pos] = unchecked((int)((uint)dctBlock[pos] * quant[idx])) >> 11;
			}
		}

		void ReadResidue(ref BinkBitReader br, int masksCount)
		{
			var listStart = 64;
			var listEnd = 64;
			var nzCount = 0;

			coefList[listEnd] = 4;
			modeList[listEnd++] = 0;
			coefList[listEnd] = 24;
			modeList[listEnd++] = 0;
			coefList[listEnd] = 44;
			modeList[listEnd++] = 0;
			coefList[listEnd] = 0;
			modeList[listEnd++] = 2;

			var scan = BinkData.Scan;
			for (var mask = 1 << br.ReadBits(3); mask != 0; mask >>= 1)
			{
				for (var i = 0; i < nzCount; i++)
				{
					if (br.ReadBit() == 0)
						continue;

					var pos = nzCoeff[i];
					if (residueBlock[pos] < 0)
						residueBlock[pos] = (short)(residueBlock[pos] - mask);
					else
						residueBlock[pos] = (short)(residueBlock[pos] + mask);

					masksCount--;
					if (masksCount < 0)
						return;
				}

				var listPos = listStart;
				while (listPos < listEnd)
				{
					if ((coefList[listPos] | modeList[listPos]) == 0 || br.ReadBit() == 0)
					{
						listPos++;
						continue;
					}

					var ccoef = coefList[listPos];
					var mode = modeList[listPos];
					switch (mode)
					{
						case 0:
							coefList[listPos] = ccoef + 4;
							modeList[listPos] = 1;
							goto case 2;

						case 2:
							if (mode == 2)
							{
								coefList[listPos] = 0;
								modeList[listPos++] = 0;
							}

							for (var i = 0; i < 4; i++, ccoef++)
							{
								if (br.ReadBit() != 0)
								{
									coefList[--listStart] = ccoef;
									modeList[listStart] = 3;
								}
								else
								{
									var pos = scan[ccoef];
									nzCoeff[nzCount++] = pos;
									var sign = -br.ReadBit();
									residueBlock[pos] = (short)((mask ^ sign) - sign);
									masksCount--;
									if (masksCount < 0)
										return;
								}
							}

							break;

						case 1:
							modeList[listPos] = 2;
							for (var i = 0; i < 3; i++)
							{
								ccoef += 4;
								coefList[listEnd] = ccoef;
								modeList[listEnd++] = 2;
							}

							break;

						case 3:
						{
							var pos = scan[ccoef];
							nzCoeff[nzCount++] = pos;
							var sign = -br.ReadBit();
							residueBlock[pos] = (short)((mask ^ sign) - sign);
							coefList[listPos] = 0;
							modeList[listPos++] = 0;
							masksCount--;
							if (masksCount < 0)
								return;
							break;
						}
					}
				}
			}
		}

		bool PutMotionPixels(byte[] dstPlane, int dstOffset, byte[] prevPlane, int prevOffset, int stride, int refEnd)
		{
			var xoff = GetValue(SrcXOff);
			var yoff = GetValue(SrcYOff);
			var refOff = prevOffset + xoff + yoff * stride;
			if (refOff < 0 || refOff > refEnd)
				return false;

			if (ReferenceEquals(dstPlane, prevPlane) && refOff + 8 * stride > dstOffset && refOff < dstOffset + 8 * stride)
				BinkDsp.CopyBlock8x8Overlapped(dstPlane, dstOffset, refOff, stride, overlapScratch);
			else
				BinkDsp.CopyBlock8x8(dstPlane, dstOffset, prevPlane, refOff, stride);

			return true;
		}

		bool DecodePlane(ref BinkBitReader br, int planeIdx, bool isChroma)
		{
			var stride = planeStrides[planeIdx];
			var bw = isChroma ? (Header.Width + 15) >> 4 : (Header.Width + 7) >> 3;
			var bh = isChroma ? (Header.Height + 15) >> 4 : (Header.Height + 7) >> 3;
			var planeWidth = isChroma ? (Header.Width + 1) >> 1 : Header.Width;
			var planeHeight = isChroma ? (Header.Height + 1) >> 1 : Header.Height;

			var dstPlane = currentPlanes[planeIdx];
			var prevPlane = hasPreviousFrame ? previousPlanes[planeIdx] : dstPlane;

			if (version == 'k' && br.ReadBit() != 0)
			{
				var fill = (byte)br.ReadBits(8);
				for (var y = 0; y < planeHeight; y++)
					dstPlane.AsSpan(y * stride, planeWidth).Fill(fill);

				br.Align32();
				return true;
			}

			InitLengths(Math.Max(planeWidth, 8), bw);
			for (var i = 0; i < NumSrc; i++)
			{
				if (!ReadBundleHeaders(ref br, i))
					return false;
			}

			var refEnd = (bw - 1 + stride * (bh - 1)) * 8;
			for (var i = 0; i < 64; i++)
				coordMap[i] = (i & 7) + (i >> 3) * stride;

			for (var by = 0; by < bh; by++)
			{
				if (!ReadBlockTypes(ref br, bundles[SrcBlockTypes])
					|| !ReadBlockTypes(ref br, bundles[SrcSubBlockTypes])
					|| !ReadColors(ref br, bundles[SrcColors])
					|| !ReadPatterns(ref br, bundles[SrcPattern])
					|| !ReadMotionValues(ref br, bundles[SrcXOff])
					|| !ReadMotionValues(ref br, bundles[SrcYOff])
					|| !ReadDcs(ref br, bundles[SrcIntraDc], DcStartBits, false)
					|| !ReadDcs(ref br, bundles[SrcInterDc], DcStartBits, true)
					|| !ReadRuns(ref br, bundles[SrcRun]))
					return false;

				var dstOff = 8 * by * stride;
				var prevOff = dstOff;

				for (var bx = 0; bx < bw; bx++, dstOff += 8, prevOff += 8)
				{
					var blk = GetValue(SrcBlockTypes);

					// 16x16 SCALED_BLOCK on odd row or odd column is part of an already-decoded 16x16 block
					if ((((by & 1) != 0) || ((bx & 1) != 0)) && blk == ScaledBlock)
					{
						bx++;
						dstOff += 8;
						prevOff += 8;
						continue;
					}

					switch (blk)
					{
						case SkipBlock:
							BinkDsp.CopyBlock8x8(dstPlane, dstOff, prevPlane, prevOff, stride);
							break;

						case ScaledBlock:
						{
							var subBlk = GetValue(SrcSubBlockTypes);
							switch (subBlk)
							{
								case RunBlock:
								{
									if (br.BitsLeft < 4)
										return false;

									var scan = BinkData.Patterns[br.ReadBits(4)];
									var scanPos = 0;
									var i = 0;
									do
									{
										var run = GetValue(SrcRun) + 1;
										i += run;
										if (i > 64)
											return false;

										if (br.ReadBit() != 0)
										{
											var v = (byte)GetValue(SrcColors);
											for (var j = 0; j < run; j++)
												scaledBlockBuf[scan[scanPos++]] = v;
										}
										else
										{
											for (var j = 0; j < run; j++)
												scaledBlockBuf[scan[scanPos++]] = (byte)GetValue(SrcColors);
										}
									}
									while (i < 63);

									if (i == 63)
										scaledBlockBuf[scan[scanPos]] = (byte)GetValue(SrcColors);
									break;
								}

								case IntraBlock:
								{
									Array.Clear(dctBlock, 0, 64);
									dctBlock[0] = GetValue(SrcIntraDc);
									var quantIdx = ReadDctCoeffs(ref br, -1, out var coefCount);
									if (quantIdx < 0)
										return false;

									UnquantizeDctCoeffs(BinkData.IntraQuant[quantIdx], coefCount);
									BinkDsp.IdctPut(scaledBlockBuf, 0, 8, dctBlock, idctTemp);
									break;
								}

								case FillBlock:
								{
									var v = (byte)GetValue(SrcColors);
									BinkDsp.FillBlock(dstPlane, dstOff, stride, v, 16);
									break;
								}

								case PatternBlock:
								{
									var c0 = (byte)GetValue(SrcColors);
									var c1 = (byte)GetValue(SrcColors);
									for (var j = 0; j < 8; j++)
									{
										var pat = GetValue(SrcPattern);
										var row = j * 8;
										for (var i = 0; i < 8; i++, pat >>= 1)
											scaledBlockBuf[row + i] = (pat & 1) == 0 ? c0 : c1;
									}

									break;
								}

								case RawBlock:
								{
									for (var i = 0; i < 64; i++)
										scaledBlockBuf[i] = (byte)GetValue(SrcColors);
									break;
								}

								default:
									return false;
							}

							if (subBlk != FillBlock)
								BinkDsp.ScaleBlock(scaledBlockBuf, dstPlane, dstOff, stride);

							bx++;
							dstOff += 8;
							prevOff += 8;
							break;
						}

						case MotionBlock:
							if (!PutMotionPixels(dstPlane, dstOff, prevPlane, prevOff, stride, refEnd))
								return false;
							break;

						case RunBlock:
						{
							var scan = BinkData.Patterns[br.ReadBits(4)];
							var scanPos = 0;
							var i = 0;
							do
							{
								var run = GetValue(SrcRun) + 1;
								i += run;
								if (i > 64)
									return false;

								if (br.ReadBit() != 0)
								{
									var v = (byte)GetValue(SrcColors);
									for (var j = 0; j < run; j++)
										dstPlane[dstOff + coordMap[scan[scanPos++]]] = v;
								}
								else
								{
									for (var j = 0; j < run; j++)
										dstPlane[dstOff + coordMap[scan[scanPos++]]] = (byte)GetValue(SrcColors);
								}
							}
							while (i < 63);

							if (i == 63)
								dstPlane[dstOff + coordMap[scan[scanPos]]] = (byte)GetValue(SrcColors);
							break;
						}

						case ResidueBlock:
						{
							if (!PutMotionPixels(dstPlane, dstOff, prevPlane, prevOff, stride, refEnd))
								return false;

							Array.Clear(residueBlock, 0, 64);
							var masksCount = br.ReadBits(7);
							ReadResidue(ref br, masksCount);
							BinkDsp.AddPixels8(dstPlane, dstOff, stride, residueBlock);
							break;
						}

						case IntraBlock:
						{
							Array.Clear(dctBlock, 0, 64);
							dctBlock[0] = GetValue(SrcIntraDc);
							var quantIdx = ReadDctCoeffs(ref br, -1, out var coefCount);
							if (quantIdx < 0)
								return false;

							UnquantizeDctCoeffs(BinkData.IntraQuant[quantIdx], coefCount);
							BinkDsp.IdctPut(dstPlane, dstOff, stride, dctBlock, idctTemp);
							break;
						}

						case FillBlock:
						{
							var v = (byte)GetValue(SrcColors);
							BinkDsp.FillBlock(dstPlane, dstOff, stride, v, 8);
							break;
						}

						case InterBlock:
						{
							if (!PutMotionPixels(dstPlane, dstOff, prevPlane, prevOff, stride, refEnd))
								return false;

							Array.Clear(dctBlock, 0, 64);
							dctBlock[0] = GetValue(SrcInterDc);
							var quantIdx = ReadDctCoeffs(ref br, -1, out var coefCount);
							if (quantIdx < 0)
								return false;

							UnquantizeDctCoeffs(BinkData.InterQuant[quantIdx], coefCount);
							BinkDsp.IdctAdd(dstPlane, dstOff, stride, dctBlock, idctTemp);
							break;
						}

						case PatternBlock:
						{
							var c0 = (byte)GetValue(SrcColors);
							var c1 = (byte)GetValue(SrcColors);
							for (var i = 0; i < 8; i++)
							{
								var pat = GetValue(SrcPattern);
								var row = dstOff + i * stride;
								for (var j = 0; j < 8; j++, pat >>= 1)
									dstPlane[row + j] = (pat & 1) == 0 ? c0 : c1;
							}

							break;
						}

						case RawBlock:
						{
							for (var i = 0; i < 8; i++)
							{
								var row = dstOff + i * stride;
								for (var j = 0; j < 8; j++)
									dstPlane[row + j] = (byte)GetValue(SrcColors);
							}

							break;
						}

						default:
							return false;
					}
				}
			}

			br.Align32();
			return true;
		}

		bool ReadBinkBBundle(ref BinkBitReader br, int bundleNum)
		{
			var b = bundles[bundleNum];
			if (!CheckReadBundleCount(ref br, b, false, out var len))
				return true;

			int bits = BinkData.BinkBBundleSizes[bundleNum];
			if (b.CurDec + len > b.Data.Length || br.BitsLeft < (long)len * bits)
				return false;

			var mask = 1 << (bits - 1);
			var isSigned = BinkData.BinkBBundleSigned[bundleNum];
			if (!isSigned)
			{
				for (var i = 0; i < len; i++)
					b.Data[b.CurDec++] = (short)br.ReadBits(bits);
			}
			else
			{
				for (var i = 0; i < len; i++)
					b.Data[b.CurDec++] = (short)(br.ReadBits(bits) - mask);
			}

			return true;
		}

		bool DecodePlaneBinkB(ref BinkBitReader br, int planeIdx, bool isKey, bool isChroma)
		{
			var stride = planeStrides[planeIdx];
			var bw = isChroma ? (Header.Width + 15) >> 4 : (Header.Width + 7) >> 3;
			var bh = isChroma ? (Header.Height + 15) >> 4 : (Header.Height + 7) >> 3;
			var ybias = isKey ? -15 : 0;

			for (var i = 0; i < BinkBNumSrc; i++)
			{
				bundles[i].CurDec = 0;
				bundles[i].CurPtr = 0;
				bundles[i].Len = 13;
				bundles[i].Done = false;
			}

			var plane = currentPlanes[planeIdx];
			var refEnd = ((bh - 1) * stride + bw - 1) * 8;
			for (var i = 0; i < 64; i++)
				coordMap[i] = (i & 7) + (i >> 3) * stride;

			for (var by = 0; by < bh; by++)
			{
				for (var i = 0; i < BinkBNumSrc; i++)
				{
					if (!ReadBinkBBundle(ref br, i))
						return false;
				}

				var dstOff = 8 * by * stride;
				for (var bx = 0; bx < bw; bx++, dstOff += 8)
				{
					var blk = GetValue(BinkBSrcBlockTypes);
					switch (blk)
					{
						case 0:
							break;

						case 1:
						{
							var scan = BinkData.Patterns[br.ReadBits(4)];
							var scanPos = 0;
							var i = 0;
							do
							{
								var mode = br.ReadBit();
								var run = br.ReadBits(BinkData.BinkBRunBits[i]) + 1;
								i += run;
								if (i > 64)
									return false;

								if (mode != 0)
								{
									var v = (byte)GetValue(BinkBSrcColors);
									for (var j = 0; j < run; j++)
										plane[dstOff + coordMap[scan[scanPos++]]] = v;
								}
								else
								{
									for (var j = 0; j < run; j++)
										plane[dstOff + coordMap[scan[scanPos++]]] = (byte)GetValue(BinkBSrcColors);
								}
							}
							while (i < 63);

							if (i == 63)
								plane[dstOff + coordMap[scan[scanPos]]] = (byte)GetValue(BinkBSrcColors);
							break;
						}

						case 2:
						{
							Array.Clear(dctBlock, 0, 64);
							dctBlock[0] = GetValue(BinkBSrcIntraDc);
							var qp = GetValue(BinkBSrcIntraQ);
							var quantIdx = ReadDctCoeffs(ref br, qp, out var coefCount);
							if (quantIdx < 0)
								return false;

							UnquantizeDctCoeffs(BinkData.BinkBIntraQuant[quantIdx], coefCount);
							BinkDsp.IdctPut(plane, dstOff, stride, dctBlock, idctTemp);
							break;
						}

						case 3:
						{
							CopyBinkBRef(plane, dstOff, stride, ybias, refEnd);
							Array.Clear(residueBlock, 0, 64);
							var masksCount = GetValue(BinkBSrcInterCoefs);
							ReadResidue(ref br, masksCount);
							BinkDsp.AddPixels8(plane, dstOff, stride, residueBlock);
							break;
						}

						case 4:
						{
							CopyBinkBRef(plane, dstOff, stride, ybias, refEnd);
							Array.Clear(dctBlock, 0, 64);
							dctBlock[0] = GetValue(BinkBSrcInterDc);
							var qp = GetValue(BinkBSrcInterQ);
							var quantIdx = ReadDctCoeffs(ref br, qp, out var coefCount);
							if (quantIdx < 0)
								return false;

							UnquantizeDctCoeffs(BinkData.BinkBInterQuant[quantIdx], coefCount);
							BinkDsp.IdctAdd(plane, dstOff, stride, dctBlock, idctTemp);
							break;
						}

						case 5:
						{
							var v = (byte)GetValue(BinkBSrcColors);
							BinkDsp.FillBlock(plane, dstOff, stride, v, 8);
							break;
						}

						case 6:
						{
							var c0 = (byte)GetValue(BinkBSrcColors);
							var c1 = (byte)GetValue(BinkBSrcColors);
							for (var i = 0; i < 8; i++)
							{
								var pat = GetValue(BinkBSrcPattern);
								var row = dstOff + i * stride;
								for (var j = 0; j < 8; j++, pat >>= 1)
									plane[row + j] = (pat & 1) == 0 ? c0 : c1;
							}

							break;
						}

						case 7:
							CopyBinkBRef(plane, dstOff, stride, ybias, refEnd);
							break;

						case 8:
						{
							for (var i = 0; i < 8; i++)
							{
								var row = dstOff + i * stride;
								for (var j = 0; j < 8; j++)
									plane[row + j] = (byte)GetValue(BinkBSrcColors);
							}

							break;
						}

						default:
							return false;
					}
				}
			}

			br.Align32();
			return true;
		}

		void CopyBinkBRef(byte[] plane, int dstOff, int stride, int ybias, int refEnd)
		{
			var xoff = GetValue(BinkBSrcXOff);
			var yoff = GetValue(BinkBSrcYOff) + ybias;
			var refOff = dstOff + xoff + yoff * stride;
			if (refOff < 0 || refOff > refEnd)
				return;

			if (refOff + 8 * stride <= dstOff || refOff >= dstOff + 8 * stride)
				BinkDsp.CopyBlock8x8(plane, dstOff, plane, refOff, stride);
			else
				BinkDsp.CopyBlock8x8Overlapped(plane, dstOff, refOff, stride, overlapScratch);
		}

		static bool ReadExact(Stream s, Span<byte> buffer)
		{
			var total = 0;
			while (total < buffer.Length)
			{
				var read = s.Read(buffer[total..]);
				if (read <= 0)
					return false;

				total += read;
			}

			return true;
		}
	}
}
