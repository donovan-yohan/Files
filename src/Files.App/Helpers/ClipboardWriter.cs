// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Files.App.Helpers
{
	internal static class ClipboardWriter
	{
		private const int MaxPayloadBytes = 16 * 1024 * 1024;

		// The launcher has its own three-second watchdog. This second deadline also covers
		// a child which never reaches its entry point or never drains stdin.
		internal static async Task<uint> PublishAsync(IReadOnlyList<string> paths, uint effect, uint sequence, Func<bool> isCurrent)
		{
			using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			var token = deadline.Token;
			return await Task.Run(() => Publish(paths, effect, sequence, isCurrent, token), token).WaitAsync(token);
		}

		private static uint Publish(IReadOnlyList<string> paths, uint effect, uint sequence, Func<bool> isCurrent, CancellationToken token)
		{
			if (paths.Count == 0 || effect is not (1 or 2 or 5) || sequence == 0)
				return 0;

			int chars = 1;
			foreach (var path in paths)
			{
				if (string.IsNullOrEmpty(path) || path.Contains('\0') || !Path.IsPathFullyQualified(path))
					return 0;

				chars = checked(chars + path.Length + 1);
				if (chars > MaxPayloadBytes / sizeof(char))
					return 0;
			}

			if (!isCurrent() || token.IsCancellationRequested)
				return 0;

			using var process = new Process();
			process.StartInfo = new ProcessStartInfo
			{
				FileName = Path.Combine(AppContext.BaseDirectory, "Assets", "FilesOpenDialog", "Files.App.Launcher.exe"),
				Arguments = "--files-clipboard-v1",
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				StandardInputEncoding = new UTF8Encoding(false),
			};
			if (!process.Start())
				return 0;

			using var registration = token.Register(() =>
			{
				try
				{
					process.Kill();
				}
				catch (InvalidOperationException) { }
				catch (System.ComponentModel.Win32Exception) { }
			});

			using (var writer = new BinaryWriter(new BufferedStream(process.StandardInput.BaseStream)))
			{
				if (!isCurrent() || token.IsCancellationRequested)
					return 0;

				writer.Write(0x31424346u); // FCB1, followed by the UTF-16 file list
				writer.Write(sequence);
				writer.Write(effect);
				writer.Write(chars * sizeof(char));
				foreach (var path in paths)
				{
					writer.Write(MemoryMarshal.AsBytes(path.AsSpan()));
					writer.Write((ushort)0);
				}
				writer.Write((ushort)0);
			}

			if (!process.WaitForExit(5000))
				throw new TimeoutException();
			if (process.ExitCode is 2 or 3 or 4) // Invalid, superseded or busy: no write attempted.
				return 0;
			if (process.ExitCode != 0)
				throw new IOException($"Clipboard writer exited with code {process.ExitCode}.");

			// Legacy launchers can exit successfully without recognizing the switch.
			using var reader = new BinaryReader(process.StandardOutput.BaseStream);
			var magic = reader.ReadUInt32();
			var committed = reader.ReadUInt32();
			if (magic != 0x31424346u || committed == 0 || committed == sequence)
				throw new InvalidDataException("Invalid clipboard receipt.");
			return committed;
		}
	}
}
