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
using System.IO;
using OpenRA.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	public sealed class Sheet : IDisposable
	{
		bool dirty;
		bool releaseBufferOnCommit;
		ITexture texture;
		byte[] data;

		// RAPX: whether the texture holds pixels (a sheet released before anything was packed has an empty texture,
		// which must not be read back when packing resumes)
		bool textureHasData;

		public readonly Size Size;
		public readonly SheetType Type;

		/// <summary>RAPX: time spent sending sheet pixels to the GPU, for load-time profiling.</summary>
		public static readonly System.Diagnostics.Stopwatch UploadTime = new();

		public byte[] GetData()
		{
			CreateBuffer();
			return data;
		}

		public bool Buffered => data != null || texture == null;

		public Sheet(SheetType type, Size size)
		{
			Type = type;
			Size = size;
		}

		public Sheet(SheetType type, ITexture texture)
		{
			Type = type;
			this.texture = texture;
			Size = texture.Size;
			textureHasData = true;
		}

		public Sheet(SheetType type, Stream stream)
		{
			var png = new Png(stream);
			Size = new Size(png.Width, png.Height);
			data = new byte[4 * Size.Width * Size.Height];
			Util.FastCopyIntoSprite(new Sprite(this, new Rectangle(0, 0, png.Width, png.Height), TextureChannel.Red), png);

			Type = type;
			ReleaseBuffer();
		}

		TextureScaleFilter scaleFilter = TextureScaleFilter.Nearest;

		/// <summary>Filtering for the texture. Only true colour (BGRA) sheets can use linear filtering. RAPX: also applies
		/// to a texture that already exists (Sheet(SheetType, Stream) uploads in its constructor, so a filter set after
		/// it used to be ignored).</summary>
		public TextureScaleFilter ScaleFilter
		{
			get => scaleFilter;
			set
			{
				scaleFilter = value;
				if (texture != null)
					texture.ScaleFilter = value;
			}
		}

		public ITexture GetTexture()
		{
			if (texture == null)
			{
				texture = Game.Renderer.Context.CreateTexture();
				if (ScaleFilter != TextureScaleFilter.Nearest)
					texture.ScaleFilter = ScaleFilter;

				dirty = true;
			}

			if (data != null && dirty)
			{
				UploadTime.Start();
				texture.SetData(data, Size.Width, Size.Height);
				UploadTime.Stop();
				textureHasData = true;
				dirty = false;
				if (releaseBufferOnCommit)
					data = null;
			}

			return texture;
		}

		public Png AsPng()
		{
			if (Type == SheetType.Indexed)
				throw new InvalidOperationException("AsPng() cannot be called on Indexed sheets.");

			return new Png(GetData(), SpriteFrameType.Bgra32, Size.Width, Size.Height);
		}

		public Png AsPng(TextureChannel channel, IPalette pal)
		{
			if (Type != SheetType.Indexed)
				throw new InvalidOperationException("AsPng(TextureChannel, IPalette) can only be called on Indexed sheets.");

			var d = GetData();
			var plane = new byte[Size.Width * Size.Height];
			var dataStride = 4 * Size.Width;
			var channelOffset = (int)channel;

			for (var y = 0; y < Size.Height; y++)
				for (var x = 0; x < Size.Width; x++)
					plane[y * Size.Width + x] = d[y * dataStride + channelOffset + 4 * x];

			var palColors = new Color[Palette.Size];
			for (var i = 0; i < Palette.Size; i++)
				palColors[i] = pal.GetColor(i);

			return new Png(plane, SpriteFrameType.Indexed8, Size.Width, Size.Height, palColors);
		}

		public void CreateBuffer()
		{
			if (data != null)
				return;
			if (texture == null || !textureHasData)
				data = new byte[4 * Size.Width * Size.Height];
			else
				data = texture.GetData();
			releaseBufferOnCommit = false;
		}

		public void CommitBufferedData()
		{
			if (!Buffered)
				throw new InvalidOperationException(
					"This sheet is unbuffered. You cannot call CommitBufferedData on an unbuffered sheet. " +
					"If you need to completely replace the texture data you should set data into the texture directly. " +
					"If you need to make only small changes to the texture data consider creating a buffered sheet instead.");

			dirty = true;
		}

		public void ReleaseBuffer()
		{
			if (!Buffered)
				return;

			dirty = true;
			releaseBufferOnCommit = true;

			// Commit data from the buffer to the texture, allowing the buffer to be released and reclaimed by GC.
			if (Game.Renderer != null)
				GetTexture();
		}

		public bool ReleaseBufferAndTryTransferTo(Sheet destination)
		{
			if (Size != destination.Size)
				throw new ArgumentException("Destination sheet does not have the same size", nameof(destination));

			var buffer = data;
			ReleaseBuffer();

			// We aren't commiting data to the GPU, so let's not delete our data.
			if (Game.Renderer == null)
				return false;

			// Only transfer if the destination has no data that would be lost by overwriting.
			if (buffer != null && destination.data == null && destination.texture == null)
			{
				// RAPX: large true colour sheets are cleared in slices on several threads
				const int Slice = 4 * 1024 * 1024;
				if (buffer.Length >= 4 * Slice)
					System.Threading.Tasks.Parallel.For(0, (buffer.Length + Slice - 1) / Slice,
						i => Array.Clear(buffer, i * Slice, Math.Min(Slice, buffer.Length - i * Slice)));
				else
					Array.Clear(buffer, 0, buffer.Length);

				destination.data = buffer;
				return true;
			}

			return false;
		}

		public void Dispose()
		{
			texture?.Dispose();
		}
	}
}
