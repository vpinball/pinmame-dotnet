// pinmame-dotnet
// Copyright (C) 1999-2022 PinMAME development team and contributors
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions
// are met:
//
// 1. Redistributions of source code must retain the above copyright
// notice, this list of conditions and the following disclaimer.
//
// 2. Redistributions in binary form must reproduce the above copyright
// notice, this list of conditions and the following disclaimer in the
// documentation and/or other materials provided with the distribution.
//
// 3. Neither the name of the copyright holder nor the names of its
// contributors may be used to endorse or promote products derived
// from this software without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
// "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
// LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
// FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
// COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
// INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
// BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
// LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
// CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
// LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
// ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
// POSSIBILITY OF SUCH DAMAGE.

// ReSharper disable MemberCanBeMadeStatic.Global

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using NLog;

namespace PinMame
{
	/// <summary>
	/// PinMAME, a pinball ROM emulator.
	/// </summary>
	///
	/// <remarks>
	/// Note this doesn't use Visual PinMAME but is based on a cross-platform
	/// library.
	/// </remarks>
	public class PinMame
	{

		#region Delegates Definition

		/// <summary>
		/// A delegate, called when a game starts.
		/// </summary>
		public delegate void OnGameStartedEventHandler();

		/// <summary>
		/// A delegate, called when displays are available.
		/// </summary>
		public delegate void OnDisplayAvailableEventHandler(int index, int displayCount, PinMameDisplayLayout displayLayout);

		/// <summary>
		/// A delegate, called when a display is updated.
		/// </summary>
		public delegate void OnDisplayUpdatedEventHandler(int index, IntPtr framePtr, PinMameDisplayLayout displayLayout);

		/// <summary>
		/// A delegate, called when the audio stream is available.
		/// </summary>
		public delegate int OnAudioAvailableEventHandler(PinMameAudioInfo audioInfo);

		/// <summary>
		/// A delegate, called when the audio stream is updated.
		/// </summary>
		public delegate int OnAudioUpdatedEventHandler(IntPtr bufferPtr, int samples);

		/// <summary>
		/// A delegate, called when a mech is available.
		/// </summary>
		public delegate void OnMechAvailableEventHandler(int mechNo, PinMameMechInfo mechInfo);

		/// <summary>
		/// A delegate, called when a mech is updated.
		/// </summary>
		public delegate void OnMechUpdatedEventHandler(int mechNo, PinMameMechInfo mechInfo);

		/// <summary>
		/// A delegate, called when a solenoid is updated. <paramref name="value"/> is the
		/// raw PinMAME output state: 0/1 for binary solenoids, or 0-255 for PWM-integrated
		/// (modulated) solenoids when the driver enables modulated solenoid output (e.g.
		/// WPC/SAM). Treat <c>value &gt; 0</c> as energized; the magnitude is the duty-cycle
		/// strength.
		/// </summary>
		public delegate void OnSolenoidUpdatedEventHandler(int solenoid, int value);

		/// <summary>
		/// A delegate, called when console data is updated.
		/// </summary>
		public delegate void OnConsoleDataUpdatedEventHandler(IntPtr dataPtr, int size);

		/// <summary>
		/// A delegate, called when the CPU board sends a command to a sound board.
		/// </summary>
		/// <param name="boardNo">The sound board, 0 for machines with a single one</param>
		/// <param name="cmd">The command byte, as the sound board receives it</param>
		public delegate void OnSoundCommandEventHandler(int boardNo, int cmd);

		/// <summary>
		/// A delegate, called when a game ends.
		/// </summary>
		public delegate void OnGameEndedEventHandler();

		/// <summary>
		/// A delegate, called when a keycode is requested.
		/// </summary>
		public delegate int IsKeyPressedEventHandler(PinMameKeycode keycode);

		/// <summary>
		/// A log message from libpinmame, already formatted.
		/// </summary>
		/// <param name="level">How serious it is</param>
		/// <param name="message">The message, without a trailing line break</param>
		public delegate void OnLogMessageEventHandler(PinMameLogLevel level, string message);

		#endregion

		/// <summary>
		/// Game is started and ready to receive switch changes.
		/// </summary>
		public event OnGameStartedEventHandler OnGameStarted;

		/// <summary>
		/// A new display is available. This is called as soon as possible,
		/// and before <see cref="OnDisplayUpdated"/>.
		/// </summary>
		public event OnDisplayAvailableEventHandler OnDisplayAvailable;

		/// <summary>
		/// A display needs updating due to new content.
		/// </summary>
		public event OnDisplayUpdatedEventHandler OnDisplayUpdated;

		/// <summary>
		/// The audio stream is available. This is called as soon as possible,
		/// and before <see cref="OnAudioUpdated"/>.
		/// </summary>
		public event OnAudioAvailableEventHandler OnAudioAvailable;

		/// <summary>
		/// The audio stream needs updating due to new content.
		/// </summary>
		public event OnAudioUpdatedEventHandler OnAudioUpdated;

		/// <summary>
		/// A new mech is available.
		/// </summary>
		public event OnMechAvailableEventHandler OnMechAvailable;

		/// <summary>
		/// A mech speed or position has changed.
		/// </summary>
		public event OnMechUpdatedEventHandler OnMechUpdated;

		/// <summary>
		/// A coil state has changed.
		/// </summary>
		public event OnSolenoidUpdatedEventHandler OnSolenoidUpdated;

		/// <summary>
		/// Console data has changed.
		/// </summary>
		public event OnConsoleDataUpdatedEventHandler OnConsoleDataUpdated;

		/// <summary>
		/// The CPU board sent a command to a sound board, such as for AltSound or other sample-based
		/// replacements of the ROM's audio. Raised on the emulation thread, synchronously and in order,
		/// so handlers should be quick.
		/// </summary>
		public event OnSoundCommandEventHandler OnSoundCommand;

		/// <summary>
		/// The game has ended.
		/// </summary>
		public event OnGameEndedEventHandler OnGameEnded;

		/// <summary>
		/// The game has ended.
		/// </summary>
		public event IsKeyPressedEventHandler IsKeyPressed;

		/// <summary>
		/// libpinmame logged something. Raised on the emulation thread, synchronously, so
		/// handlers should hand the message off rather than do work.
		/// </summary>
		public event OnLogMessageEventHandler OnLogMessage;

		/// <summary>
		/// The folder(s) searched for ROM sets, separated by ';'. That's "roms" below the VPM path
		/// unless set otherwise. Setting null or an empty string goes back to that default.
		/// </summary>
		/// <exception cref="InvalidOperationException">When set while a game is running.</exception>
		public string RomPath
		{
			get => GetPath(PinMameFileType.Roms);
			set => SetPath(PinMameFileType.Roms, value);
		}

		/// <summary>
		/// The currently running game
		/// </summary>
		public string RunningGame { get; private set; }

		/// <summary>
		/// Returns whether a game is currently running.
		/// </summary>
		// LibPinMAME's PinmameIsRunning() returns a run state, not a strict boolean.
		// Observed states: 0 = stopped, 1 = running, 3 = stopping.
		public static bool IsRunning => PinMameApi.IsRunning() != 0;

		public static int RunState => PinMameApi.IsRunning();

		/// <summary>
		/// Sets a time fence where emulation is suspended when reached until the fence moves forward.
		/// </summary>
		/// <param name="timeInS">Absolute fence time in seconds.</param>
		public static void SetTimeFence(double timeInS) => PinMameApi.SetTimeFence(timeInS);

		/// <summary>
		/// Returns the hardware generation
		/// </summary>
		/// <returns>Value of the hardware generation</returns>
		public static PinMameHardwareGen CurrentHardwareGen => (PinMameHardwareGen)PinMameApi.GetHardwareGen();

		private PinMameApi.Config _config;
		private int[] _changedLamps;
		private int[] _changedGIs;
		private int[] _changedSolenoids;
		private readonly Dictionary<int, PinMameDisplayLayout> _availableDisplays = new Dictionary<int, PinMameDisplayLayout>();

		private static PinMame _instance;

		/// <summary>
		/// Resets the managed singleton instance.
		/// Intended for long-lived hosts (e.g. Unity Editor) where the process stays alive across sessions.
		/// Native PinMAME is still a singleton; this only forces a fresh managed wrapper + config.
		/// </summary>
		public static void ResetInstance()
		{
			_instance = null;
		}
		private CancellationTokenSource _availableDisplaysToken;

		private const int DisplayAvailableTimeoutMs = 1000;
		public const int MaxMechSwitches = 20;

		private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

		/// <summary>
		/// Creates or retrieves the PinMame instance.
		/// </summary>
		/// <param name="audioFormat">Audio format (Int16 / Float)</param>
		/// <param name="sampleRate">Audio sample rate</param>
		/// <param name="vpmPath">The folder holding roms, nvram, cfg etc. When null, Visual PinMAME's is used, if installed.
		/// Single folders can be moved elsewhere with <see cref="SetPath"/>.</param>
		/// <exception cref="ArgumentException">If VPM cannot be found</exception>
		public static PinMame Instance(PinMameAudioFormat audioFormat = PinMameAudioFormat.AudioFormatInt16, int sampleRate = 48000, string vpmPath = null) =>
			_instance ?? (_instance = new PinMame(audioFormat, sampleRate, vpmPath));

		private PinMame(PinMameAudioFormat audioFormat, int sampleRate, string vpmPath)
		{
			Logger.Info($"PinMame - audioFormat={audioFormat}, sampleRate={sampleRate}, vpmPath={vpmPath}, callbackAbi=v2-userdata-stdcall");

			var path = vpmPath ?? GetVpmPath();
			if (path == null) {
				throw new ArgumentException("Could not determine VPM path. Either install VPinMAME or provide it manually.", nameof(vpmPath));
			}

			if (!Directory.Exists(path)) {
				throw new ArgumentException($"Could not find VPM path - {path} does not exist.", nameof(vpmPath));
			}

			_config = new PinMameApi.Config {
				audioFormat = (PinMameApi.AudioFormat)audioFormat,
				sampleRate = sampleRate,
				vpmPath = path + Path.DirectorySeparatorChar,
				onStateUpdated = OnStateUpdatedCallbackPInvoke,
				onDisplayAvailable = OnDisplayAvailableCallbackPInvoke,
				onDisplayUpdated = OnDisplayUpdatedCallbackPInvoke,
				onAudioAvailable = OnAudioAvailableCallbackPInvoke,
				onAudioUpdated = OnAudioUpdatedCallbackPInvoke,
				onMechAvailable = OnMechAvailableCallbackPInvoke,
				onMechUpdated = OnMechUpdatedCallbackPInvoke,
				onSolenoidUpdated = OnSolenoidUpdatedCallbackPInvoke,
				onConsoleDataUpdated = OnConsoleDataUpdatedCallbackPInvoke,
				isKeyPressed = IsKeyPressedFunctionPInvoke,
				onLogMessage = OnLogMessageCallbackPInvoke,
				onSoundCommand = OnSoundCommandCallbackPInvoke,
			};
			PinMameApi.SetConfig(ref _config);
		}

		/// <summary>
		/// Re-applies the current config to the native library.
		/// Useful when the hosting runtime keeps the process alive across sessions (e.g. Unity Editor with Domain Reload disabled).
		/// </summary>
		public void ApplyConfig()
		{
			PinMameApi.SetConfig(ref _config);
		}

		/// <summary>
		/// Returns if the HandleKeyboard option is enabled or disabled.
		/// </summary>
		public bool GetHandleKeyboard() => PinMameApi.GetHandleKeyboard() == 1;

		/// <summary>
		/// Enables or disables the HandleKeyboard option.
		/// </summary>
		/// <param name="handleKeyboard">New value of the HandleKeyboard flag.</param>
		public void SetHandleKeyboard(bool handleKeyboard) => PinMameApi.SetHandleKeyboard(handleKeyboard ? 1 : 0);

		/// <summary>
		/// Returns the HandleMechanics value.
		/// </summary>
		public int GetHandleMechanics() => PinMameApi.GetHandleMechanics();

		/// <summary>
		/// Sets the HandleMechanics option.
		/// </summary>
		/// <param name="handleMechanics">New value of the HandleMechanics option.</param>
		public void SetHandleMechanics(int handleMechanics) => PinMameApi.SetHandleMechanics(handleMechanics);

		/// <summary>
		/// Returns the DMD frame data mode.
		/// </summary>
		public PinMameDmdMode GetDmdMode() => (PinMameDmdMode)PinMameApi.GetDmdMode();

		/// <summary>
		/// Sets whether DMD callbacks return brightness or raw frame data.
		/// </summary>
		/// <param name="dmdMode">New DMD frame data mode.</param>
		public void SetDmdMode(PinMameDmdMode dmdMode) => PinMameApi.SetDmdMode((PinMameApi.DmdMode)dmdMode);

		/// <summary>
		/// Overrides the folder searched for a file type, instead of its folder below the VPM path.
		/// Several folders can be given separated by ';'. The override is kept when the config is
		/// re-applied, and null or an empty string removes it again.
		/// </summary>
		/// <param name="fileType">Which files the folder is for.</param>
		/// <param name="path">The folder(s), or null for the default below the VPM path.</param>
		/// <exception cref="InvalidOperationException">When a game is running.</exception>
		public void SetPath(PinMameFileType fileType, string path)
		{
			var status = PinMameApi.SetPath((PinMameApi.FileType)fileType, path);
			if (status != PinMameApi.Status.OK) {
				throw new InvalidOperationException($"Unable to set path, fileType={fileType}, path={path}, status={status}");
			}
		}

		/// <summary>
		/// Returns the folder(s) currently searched for a file type, separated by ';'.
		/// </summary>
		/// <param name="fileType">Which files to return the folder for.</param>
		public string GetPath(PinMameFileType fileType) => Marshal.PtrToStringAnsi(PinMameApi.GetPath((PinMameApi.FileType)fileType));

		/// <summary>
		/// Returns the folder(s) Visual PinMAME is configured with for a file type, so a host can
		/// offer them as defaults or carry over VPM's NVRAM and high scores. Only reads VPM's
		/// settings: VPM doesn't need to be registered, and each folder is read on its own, since
		/// they don't have to sit next to each other.
		/// </summary>
		/// <param name="fileType">Which folder to return.</param>
		/// <returns>The existing folders, separated by ';', or null when not on Windows, not
		/// configured, or none of them exists.</returns>
		public static string FindVpmPath(PinMameFileType fileType)
		{
			if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
				return null;
			}

			string valueName;
			switch (fileType) {
				case PinMameFileType.Roms: valueName = "rompath"; break;
				case PinMameFileType.Nvram: valueName = "nvram_directory"; break;
				case PinMameFileType.Samples: valueName = "samplepath"; break;
				case PinMameFileType.Config: valueName = "cfg_directory"; break;
				case PinMameFileType.HighScore: valueName = "hiscore_directory"; break;
				default: throw new ArgumentOutOfRangeException(nameof(fileType), fileType, null);
			}

			try {
				using (var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Freeware\Visual PinMame\globals")) {
					if (!(key?.GetValue(valueName) is string path)) {
						return null;
					}

					var folders = new List<string>();
					foreach (var entry in Environment.ExpandEnvironmentVariables(path).Split(';')) {
						var folder = entry.Trim();
						if (folder.Length > 0 && Directory.Exists(folder)) {
							folders.Add(folder);
						}
					}
					return folders.Count > 0 ? string.Join(";", folders) : null;
				}

			} catch (Exception e) {
				Logger.Warn($"Could not read VPM's {valueName}: {e.Message}");
				return null;
			}
		}

		/// <summary>
		/// Starts a new game. <p/>
		///
		/// When the game has successfully started, the <see cref="OnGameStarted"/> event is triggered.
		/// </summary>
		/// <param name="gameName">Name of the game, e.g. "tz_94h"</param>
		/// <exception cref="InvalidOperationException">If there is already a game running.</exception>
		/// <exception cref="ArgumentException">If the game name is invalid.</exception>
		public void StartGame(string gameName)
		{
			Logger.Info("StartGame");
			RunningGame = gameName;
			var status = PinMameApi.Run(gameName);
			if (status != PinMameApi.Status.OK) {
				throw new InvalidOperationException($"Unable to start game, status={status}");
			}
		}

		/// <summary>
		/// Retrieves all available displays from a given game by running it.
		/// </summary>
		///
		/// <remarks>
		/// This is a blocking operation. No game must be currently running.
		/// </remarks>
		/// <param name="romId">ROM ID of the game to retrieve available displays for.</param>
		/// <returns>A dictionary where keys are the displays IDs and values are the layouts. Result is always returned on the calling thread.</returns>
		/// <exception cref="InvalidOperationException">Thrown when a game is already running.</exception>
		public Dictionary<int, PinMameDisplayLayout> GetAvailableDisplays(string romId)
		{
			if (IsRunning) {
				throw new InvalidOperationException("Cannot retrieve available displays while another game is already running.");
			}

			_availableDisplays.Clear();
			OnDisplayAvailable += ProbeOnDisplayAvailable;
			try {
				StartGame(romId);
				WaitForAvailableDisplays();
				return _availableDisplays;

			} finally {
				StopGame();
				OnDisplayAvailable -= ProbeOnDisplayAvailable;
			}
		}

		/// <summary>
		/// Retrieves a game by game name.
		/// </summary>
		/// <exception cref="InvalidOperationException">If the configuration has not been set or the game name is not found.</exception>
		public PinMameGame GetGame(string name)
		{
			Logger.Info($"GetGame: name={name}");

			PinMameGame game = null;
			var status = PinMameApi.GetGame(name, (gamePtr, userData) => {
				game = new PinMameGame(gamePtr);
			}, IntPtr.Zero);

			if (status != PinMameApi.Status.OK) {
				throw new InvalidOperationException($"Unable to get game, name={name}, status={status}");
			}

			return game;
		}

		/// <summary>
		/// Retrieves all supported games.
		/// </summary>
		/// <exception cref="InvalidOperationException">If the configuration has not been set.</exception>
		public IEnumerable<PinMameGame> GetGames()
		{
			var games = new Dictionary<string, PinMameGame>(); // game name -> game
			var clones = new List<(string, PinMameGame)>();    // parent game name -> game

			var status = PinMameApi.GetGames((gamePtr, userData) => {
				var game = new PinMameGame(gamePtr);

				if (string.IsNullOrEmpty(game.CloneOf)) {
					games[game.Name] = game;

				} else {
					clones.Add((game.CloneOf, game));
				}
			}, IntPtr.Zero);

			if (status != PinMameApi.Status.OK) {
				throw new InvalidOperationException($"Unable to get games, status={status}");
			}

			foreach (var (cloneName, clone) in clones) {
				if (games.ContainsKey(cloneName)) {
					games[cloneName].AddClone(clone);

				} else {
					games[cloneName] = clone;
				}
			}

			return games.Values;
		}

		/// <summary>
		/// Retrieves all games found in roms folder. Clones array will not be populated.
		/// </summary>
		/// <exception cref="InvalidOperationException">If the configuration has not been set.</exception>
		public IEnumerable<PinMameGame> GetFoundGames()
		{
			var games = new List<PinMameGame>();
			var status = PinMameApi.GetGames((gamePtr, userData) => {
				var game = new PinMameGame(gamePtr);
				if (game.RomFound) {
					games.Add(game);
				}
			}, IntPtr.Zero);

			if (status != PinMameApi.Status.OK) {
				throw new InvalidOperationException($"Unable to get games, status={status}");
			}

			return games;
		}

		/// <summary>
		/// Resets a game.
		/// </summary>
		public void ResetGame()
		{
			Logger.Info("ResetGame");
			PinMameApi.Reset();
		}

		/// <summary>
		/// Stops a game.
		/// </summary>
		public void StopGame()
		{
			Logger.Info("StopGame");
			StopCore();
		}

		/// <summary>
		/// Best-effort stop without requiring an initialized managed instance.
		/// Useful in Unity editor playmode transitions where the scripting domain may reload.
		/// </summary>
		public static void StopRunningGame()
		{
			StopCore();
		}

		private static int _stopInProgress;

		public static bool IsStopInProgress => System.Threading.Volatile.Read(ref _stopInProgress) != 0;

		private static void StopCore()
		{
			// PinMAME is process-global; Stop can block and must not run concurrently.
			// If another stop is in-flight, wait a little and then try to stop again.
			var sw = Stopwatch.StartNew();
			while (System.Threading.Interlocked.CompareExchange(ref _stopInProgress, 1, 0) != 0) {
				if (sw.ElapsedMilliseconds > 5000) {
					Logger.Warn("Stop skipped after waiting 5000ms for another stop to finish.");
					return;
				}
				System.Threading.Thread.Sleep(1);
			}
			try {
				var attempt = 0;
				do {
					attempt++;
					PinMameApi.Stop();
					if (!IsRunning) {
						break;
					}
					if (attempt == 1 || attempt % 10 == 0) {
						Logger.Warn($"Stop attempt {attempt} returned but run state is still {RunState}.");
					}
					System.Threading.Thread.Sleep(10);
				} while (sw.ElapsedMilliseconds < 5000);

				if (IsRunning) {
					Logger.Error($"Stop timed out after {sw.ElapsedMilliseconds}ms with run state {RunState}.");
				}
			}
			catch (Exception e) {
				Logger.Warn(e, "Stop raised an exception.");
				// Best effort; native library may not be loaded.
			}
			finally {
				System.Threading.Volatile.Write(ref _stopInProgress, 0);
			}
		}

		/// <summary>
		/// Pauses a game.
		/// </summary>
		/// <exception cref="InvalidOperationException"></exception>
		public void Pause()
		{
			Logger.Info("Pause");

			var status = PinMameApi.Pause(1);
			if (status != PinMameApi.Status.OK) {
				throw new InvalidOperationException($"Unable to pause game, status={status}");
			}
		}

		/// <summary>
		/// Continues a paused game.
		/// </summary>
		/// <exception cref="InvalidOperationException"></exception>
		public void Continue()
		{
			Logger.Info("Continue");

			var status = PinMameApi.Pause(0);
			if (status != PinMameApi.Status.OK) {
				throw new InvalidOperationException($"Unable to continue game, status={status}");
			}
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnStateUpdatedCallback))]
		private static void OnStateUpdatedCallbackPInvoke(int state, IntPtr userData)
		{
			_instance.OnStateUpdatedCallback(state);
		}

		private void OnStateUpdatedCallback(int state)
		{
			Logger.Debug($"OnStateUpdatedCallback - state={state}");

			if (state == 1) {
				_changedLamps = new int[PinMameApi.GetMaxLamps() * 2];
				_changedGIs = new int[PinMameApi.GetMaxGIs() * 2];
				_changedSolenoids = new int[PinMameApi.GetMaxSolenoids() * 2];

				OnGameStarted?.Invoke();
			}
			else {
				OnGameEnded?.Invoke();
				RunningGame = null;
			}
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnDisplayAvailableCallback))]
		private static void OnDisplayAvailableCallbackPInvoke(int index, int displayCount, ref PinMameApi.DisplayLayout displayLayoutRef, IntPtr userData)
		{
			_instance.OnDisplayAvailableCallback(index, displayCount, ref displayLayoutRef);
		}

		private void OnDisplayAvailableCallback(int index, int displayCount, ref PinMameApi.DisplayLayout displayLayoutRef)
		{
			var displayLayout = new PinMameDisplayLayout(displayLayoutRef, PinMameApi.GetHardwareGen());

			Logger.Trace($"OnDisplayAvailableCallback - index={index}, displayCount={displayCount}, displayLayout={displayLayout}");

			OnDisplayAvailable?.Invoke(index, displayCount, displayLayout);
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnDisplayUpdatedCallback))]
		private static void OnDisplayUpdatedCallbackPInvoke(int index, IntPtr framePtr, ref PinMameApi.DisplayLayout displayLayoutRef, IntPtr userData)
		{
			_instance.OnDisplayUpdatedCallback(index, framePtr, ref displayLayoutRef);
		}

		private void OnDisplayUpdatedCallback(int index, IntPtr framePtr, ref PinMameApi.DisplayLayout displayLayoutRef)
		{
			try {
				var displayLayout = new PinMameDisplayLayout(displayLayoutRef);

				Logger.Trace($"OnDisplayUpdatedCallback - index={index}, displayLayout={displayLayout}");

				OnDisplayUpdated?.Invoke(index, framePtr, displayLayout);
			}
			catch (Exception e) {
				Logger.Error(e, $"OnDisplayUpdated callback failed. index={index}");
			}
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnAudioAvailableCallback))]
		private static int OnAudioAvailableCallbackPInvoke(ref PinMameApi.AudioInfo audioInfoRef, IntPtr userData)
		{
			return _instance.OnAudioAvailableCallback(ref audioInfoRef);
		}

		private int OnAudioAvailableCallback(ref PinMameApi.AudioInfo audioInfoRef)
		{ 
			var audioInfo = new PinMameAudioInfo(audioInfoRef);

			Logger.Trace($"OnAudioAvailableCallback - audioInfo={audioInfo}");

			return OnAudioAvailable?.Invoke(audioInfo) ?? 0;
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnAudioUpdatedCallback))]
		private static int OnAudioUpdatedCallbackPInvoke(IntPtr bufferPtr, int samples, IntPtr userData)
		{
			return _instance.OnAudioUpdatedCallback(bufferPtr, samples);
		}

		private int OnAudioUpdatedCallback(IntPtr bufferPtr, int samples)
		{
			try {
				Logger.Trace($"OnAudioUpdatedCallback - samples={samples}");

				return OnAudioUpdated?.Invoke(bufferPtr, samples) ?? 0;
			}
			catch (Exception e) {
				Logger.Error(e, $"OnAudioUpdated callback failed. samples={samples}");
				return 0;
			}
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnMechAvailableCallback))]
		private static void OnMechAvailableCallbackPInvoke(int mechNo, ref PinMameApi.MechInfo mechInfoRef, IntPtr userData)
		{
			_instance.OnMechAvailableCallback(mechNo, ref mechInfoRef);
		}

		private void OnMechAvailableCallback(int mechNo, ref PinMameApi.MechInfo mechInfoRef)
		{
			var mechInfo = new PinMameMechInfo(mechInfoRef);

			Logger.Trace($"OnMechAvailableCallback - mechNo={mechNo}, mechInfo={mechInfo}");

			OnMechAvailable?.Invoke(mechNo, mechInfo);
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnMechUpdatedCallback))]
		private static void OnMechUpdatedCallbackPInvoke(int mechNo, ref PinMameApi.MechInfo mechInfoRef, IntPtr userData)
		{
			_instance.OnMechUpdatedCallback(mechNo, ref mechInfoRef);
		}

		private void OnMechUpdatedCallback(int mechNo, ref PinMameApi.MechInfo mechInfoRef)
		{
			var mechInfo = new PinMameMechInfo(mechInfoRef);

			Logger.Trace($"OnMechUpdatedCallback - mechNo={mechNo}, mechInfo={mechInfo}");

			_instance.OnMechUpdated?.Invoke(mechNo, mechInfo);
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnSolenoidUpdatedCallback))]
		private static void OnSolenoidUpdatedCallbackPInvoke(ref PinMameApi.SolenoidState solenoidState, IntPtr userData)
		{
			_instance.OnSolenoidUpdatedCallback(solenoidState.solNo, solenoidState.state);
		}

		private void OnSolenoidUpdatedCallback(int solenoid, int value)
		{
			try {
				Logger.Debug($"OnSolenoidUpdatedCallback - solenoid={solenoid}, value={value}");

				OnSolenoidUpdated?.Invoke(solenoid, value);
			}
			catch (Exception e) {
				Logger.Error(e, $"OnSolenoidUpdated callback failed. solenoid={solenoid}");
			}
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnConsoleDataUpdatedCallback))]
		private static void OnConsoleDataUpdatedCallbackPInvoke(IntPtr dataPtr, int size, IntPtr userData)
		{
			_instance.OnConsoleDataUpdatedCallback(dataPtr, size);
		}

		private void OnConsoleDataUpdatedCallback(IntPtr dataPtr, int size)
		{
			Logger.Debug($"OnConsoleDataUpdatedCallback - size={size}");

			OnConsoleDataUpdated?.Invoke(dataPtr, size);
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnSoundCommandCallback))]
		private static void OnSoundCommandCallbackPInvoke(int boardNo, int cmd, IntPtr userData)
		{
			_instance?.OnSoundCommandCallback(boardNo, cmd);
		}

		private void OnSoundCommandCallback(int boardNo, int cmd)
		{
			try {
				OnSoundCommand?.Invoke(boardNo, cmd);
			}
			catch (Exception e) {
				Logger.Error(e, $"OnSoundCommand callback failed. boardNo={boardNo}, cmd={cmd}");
			}
		}

		[MonoPInvokeCallback(typeof(PinMameApi.IsKeyPressedFunction))]
		private static int IsKeyPressedFunctionPInvoke(PinMameApi.Keycode keycode, IntPtr userData)
		{
			return _instance.IsKeyPressedFunction(keycode);
		}

		private int IsKeyPressedFunction(PinMameApi.Keycode keycode)
		{
			Logger.Trace($"IsKeyPressedFunction - keycode={keycode}");

			return IsKeyPressed?.Invoke((PinMameKeycode)keycode) ?? 0;
		}

		[MonoPInvokeCallback(typeof(PinMameApi.OnLogMessageCallback))]
		private static void OnLogMessageCallbackPInvoke(PinMameApi.LogLevel logLevel, IntPtr format, IntPtr args, IntPtr userData)
		{
			// the va_list is only valid now, so it's formatted before anything else
			var instance = _instance;
			if (instance?.OnLogMessage == null) {
				return;
			}
			try {
				var message = PinMameLogFormatter.Format(format, args);
				instance.OnLogMessage((PinMameLogLevel)logLevel, message);
			}
			catch (Exception e) {
				// never let an exception unwind into native code
				Logger.Error(e, "OnLogMessage callback failed.");
			}
		}

		/// <summary>
		/// Blocks until either all available displays have been announced, or <see cref="DisplayAvailableTimeoutMs"/> milliseconds pass.
		/// </summary>
		private void WaitForAvailableDisplays()
		{
			_availableDisplaysToken = new CancellationTokenSource();
			var t = Task.Run(async () => {
				await Task.Delay(DisplayAvailableTimeoutMs, _availableDisplaysToken.Token);
			});
			try {
				t.Wait();
			} catch (AggregateException) {
				// task was cancelled, all good.
			}
		}

		private void ProbeOnDisplayAvailable(int index, int displayCount, PinMameDisplayLayout displayLayout)
		{
			_availableDisplays[index] = displayLayout;
			if (displayCount == _availableDisplays.Count) {
				_availableDisplaysToken.Cancel();
			}
		}

		private static string GetVpmPath()
		{
			try
			{
				if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
					var reg = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes\VPinMAME.Controller\CLSID");
					if (reg != null) {
						var clsId = reg.GetValue(null).ToString();
						var x64Suffix = Environment.Is64BitOperatingSystem ? @"WOW6432Node\" : "";
						reg = Registry.ClassesRoot.OpenSubKey(x64Suffix + @"CLSID\" + clsId + @"\InprocServer32");
						if (reg != null) {
							reg = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Freeware\Visual PinMame\globals");

							if (reg != null) {
								var path = reg.GetValue("rompath").ToString();

								if (path.EndsWith(@"\roms")) {
									return path.Substring(0, path.Length - 5);
								}
								else {
									Logger.Warn($"Rom Path {path} last folder is not 'roms'");
								}
							}
							else {
								Logger.Warn($"Could not Rom Path in registry.");
							}
						}
						else {
							Logger.Warn($"Could not find CLSID {clsId} of VPinMAME.dll.");
						}
					}
					else {
						Logger.Warn("Looks like VPinMAME.Controller is not registered on the system!");
					}
				}
				else {
					var profilePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
					var path = Path.GetFullPath(Path.Combine(profilePath, ".pinmame"));

					if (Directory.Exists(path)) {
						return path;
					}
					else {
						Logger.Warn($"Could not find .pinmame folder in {profilePath}");
					}
				}
			}

			catch (Exception e)
			{
				Logger.Error($"ERROR: {e}");
			}

			return null;
		}

		/// <summary>
		/// Returns the state of a given switch.
		/// </summary>
		/// <param name="slot">Slot number of the switch</param>
		/// <returns>Value of the switch</returns>
		public bool GetSwitch(int slot) => PinMameApi.GetSwitch(slot) != 0;

		/// <summary>
		/// Sets the state of a given switch.
		/// </summary>
		/// <param name="slot">Slot number of the switch</param>
		/// <param name="state">New value of the switch</param>
		public void SetSwitch(int slot, bool state) => PinMameApi.SetSwitch(slot, state ? 1 : 0);

		/// <summary>
		/// Returns the maximal supported number of lamps.
		/// </summary>
		/// <returns>Number of lamps</returns>
		public int GetMaxLamps() => PinMameApi.GetMaxLamps();

		/// <summary>
		/// Clears and updates a list with all changed lamps since the last call. <p/>
		/// </summary>
		/// <remarks>
		/// This API allows to perform a GC-free operation. See also <see cref="GetChangedLamps()"/>.
		/// </remarks>
		public void GetChangedLamps(List<PinMameLampInfo> list)
		{
			list.Clear();
			var num = PinMameApi.GetChangedLamps(_changedLamps);

			for (var index = 0; index < num; index++) {
				list.Add(new PinMameLampInfo(_changedLamps[index * 2], _changedLamps[(index * 2) + 1]));
			}
		}

		/// <summary>
		/// Returns an array of all changed lamps since the last call.
		/// </summary>
		/// <remarks>
		/// This call produces a little bit of garbage, since the result array is created on each call.
		/// </remarks>
		/// <returns>Array of Id/Value pairs.</returns>
		public PinMameLampInfo[] GetChangedLamps()
		{
			var num = PinMameApi.GetChangedLamps(_changedLamps);

			PinMameLampInfo[] array = new PinMameLampInfo[num];

			for (int index = 0; index < num; index++) {
				array[index] = new PinMameLampInfo(_changedLamps[index * 2], _changedLamps[(index * 2) + 1]);
			}

			return array;
		}

		/// <summary>
		/// Returns the maximal supported number of GIs.
		/// </summary>
		/// <returns>Number of GIs</returns>
		public int GetMaxGIs() => PinMameApi.GetMaxGIs();

		/// <summary>
		/// Clears and updates a list with all changed GIs since the last call.
		/// </summary>
		/// <remarks>
		/// This API allows to perform a GC-free operation. See also <see cref="GetChangedGIs()"/>.
		/// </remarks>
		/// <param name="list">List to write the result to.</param>
		public void GetChangedGIs(List<PinMameLampInfo> list)
		{
			list.Clear();
			var num = PinMameApi.GetChangedGIs(_changedGIs);
			for (var index = 0; index < num; index++) {
				list.Add(new PinMameLampInfo(_changedGIs[index * 2], _changedGIs[(index * 2) + 1]));
			}
		}

		/// <summary>
		/// Returns an array of all changed GIs since the last call.
		/// </summary>
		/// <remarks>
		/// This call produces a little bit of garbage, since the result array is created on each call.
		/// </remarks>
		/// <returns>Array of Id/Value pairs.</returns>
		public PinMameLampInfo[] GetChangedGIs()
		{
			var num = PinMameApi.GetChangedGIs(_changedGIs);

			PinMameLampInfo[] array = new PinMameLampInfo[num];

			for (int index = 0; index < num; index++) {
				array[index] = new PinMameLampInfo(_changedGIs[index * 2], _changedGIs[(index * 2) + 1]);
			}

			return array;
		}

		/// <summary>
		/// Returns which outputs PinMAME reports as physical, PWM-integrated levels.
		/// </summary>
		/// <returns>The physical output mask, <see cref="PinMamePhysicalOutputs.None"/> by default.</returns>
		public PinMamePhysicalOutputs GetPhysicalOutputs() => (PinMamePhysicalOutputs)PinMameApi.GetSolenoidMask(2);

		/// <summary>
		/// Sets which outputs PinMAME reports as physical, PWM-integrated levels (0-255) instead of binary
		/// states. Same as <c>Controller.SolMask(2)</c> in VPinMAME.
		/// </summary>
		/// <remarks>
		/// Call it after <see cref="ApplyConfig"/> (which resets PinMAME's options), before or after starting
		/// the game. <p/>
		///
		/// libpinmame integrates physical outputs on request only: <see cref="GetChangedLamps(List{PinMameLampInfo})"/>,
		/// <see cref="GetChangedGIs(List{PinMameLampInfo})"/> and <see cref="GetChangedSolenoids(List{PinMameSolenoidInfo})"/>
		/// update the levels they return. The <see cref="OnSolenoidUpdated"/> event reports the solenoid levels as
		/// they were at the last such call, so with <see cref="PinMamePhysicalOutputs.Solenoids"/> a client that
		/// relies on the event must still call <see cref="GetChangedSolenoids(List{PinMameSolenoidInfo})"/>
		/// regularly (e.g. once per physics tick), or the event never fires.
		/// </remarks>
		/// <param name="outputs">Outputs to report as physical levels.</param>
		public void SetPhysicalOutputs(PinMamePhysicalOutputs outputs) => PinMameApi.SetSolenoidMask(2, (uint)outputs);

		/// <summary>
		/// Returns a solenoid mask value, like <c>Controller.SolMask(low)</c> in VPinMAME.
		/// </summary>
		/// <remarks>
		/// 0 and 1 are the binary masks of solenoids 1-32 and 33-64, 2 is the physical output mask (see
		/// <see cref="GetPhysicalOutputs"/>), and 1001+, 1201+, 1301+ and 2001+ read the device type of
		/// solenoid, GI, lamp and alphanumeric segment outputs (see <see cref="GetModOutputType"/>).
		/// </remarks>
		/// <param name="low">Which mask to read</param>
		/// <returns>Mask value</returns>
		public uint GetSolenoidMask(int low) => PinMameApi.GetSolenoidMask(low);

		/// <summary>
		/// Sets a solenoid mask value, like <c>Controller.SolMask(low) = mask</c> in VPinMAME. See
		/// <see cref="GetSolenoidMask"/> for the meaning of <paramref name="low"/>.
		/// </summary>
		/// <param name="low">Which mask to write</param>
		/// <param name="mask">New value</param>
		public void SetSolenoidMask(int low, uint mask) => PinMameApi.SetSolenoidMask(low, mask);

		/// <summary>
		/// Returns the device PinMAME models on an output in physical mode.
		/// </summary>
		/// <remarks>
		/// The game driver sets the types when the game starts, so call this while a game is running.
		/// </remarks>
		/// <param name="output">Output class</param>
		/// <param name="no">Output number, starting at 1</param>
		/// <returns>Device type</returns>
		public PinMameModOutputType GetModOutputType(PinMameModOutput output, int no)
			=> (PinMameModOutputType)PinMameApi.GetModOutputType((PinMameApi.ModOutputType)output, no);

		/// <summary>
		/// Changes the device PinMAME models on an output in physical mode, for example a flasher with a
		/// #906 bulb instead of the driver's #89.
		/// </summary>
		/// <remarks>
		/// The game driver sets the types when the game starts and would overwrite earlier changes, so call
		/// this after the game has started.
		/// </remarks>
		/// <param name="output">Output class</param>
		/// <param name="no">Output number, starting at 1</param>
		/// <param name="type">New device type</param>
		public void SetModOutputType(PinMameModOutput output, int no, PinMameModOutputType type)
			=> PinMameApi.SetModOutputType((PinMameApi.ModOutputType)output, no, (int)type);

		/// <summary>
		/// Returns the maximal supported number of solenoids.
		/// </summary>
		/// <returns>Number of solenoids</returns>
		public int GetMaxSolenoids() => PinMameApi.GetMaxSolenoids();

		/// <summary>
		/// Returns the state of a solenoid: 0 or 1, or 0-255 with physical or modulated solenoids.
		/// </summary>
		/// <param name="solNo">Solenoid number, starting at 1</param>
		/// <returns>Solenoid state</returns>
		public int GetSolenoid(int solNo) => PinMameApi.GetSolenoid(solNo);

		/// <summary>
		/// Clears and updates a list with all solenoids that changed since the last call. With physical
		/// solenoids, this also brings their levels up to date, see <see cref="SetPhysicalOutputs"/>.
		/// </summary>
		/// <remarks>
		/// This API allows to perform a GC-free operation. See also <see cref="GetChangedSolenoids()"/>.
		/// </remarks>
		/// <param name="list">List to write the result to.</param>
		public void GetChangedSolenoids(List<PinMameSolenoidInfo> list)
		{
			list.Clear();
			var num = PinMameApi.GetChangedSolenoids(_changedSolenoids);
			for (var index = 0; index < num; index++) {
				list.Add(new PinMameSolenoidInfo(_changedSolenoids[index * 2], _changedSolenoids[(index * 2) + 1]));
			}
		}

		/// <summary>
		/// Returns an array of all solenoids that changed since the last call.
		/// </summary>
		/// <remarks>
		/// This call produces a little bit of garbage, since the result array is created on each call.
		/// </remarks>
		/// <returns>Array of Id/Value pairs.</returns>
		public PinMameSolenoidInfo[] GetChangedSolenoids()
		{
			var num = PinMameApi.GetChangedSolenoids(_changedSolenoids);
			var array = new PinMameSolenoidInfo[System.Math.Max(num, 0)];
			for (var index = 0; index < num; index++) {
				array[index] = new PinMameSolenoidInfo(_changedSolenoids[index * 2], _changedSolenoids[(index * 2) + 1]);
			}
			return array;
		}

		/// <summary>
		/// Returns the maximal supported number of Mechs.
		/// </summary>
		/// <returns>Number of Mechs</returns>
		public int GetMaxMechs() => PinMameApi.GetMaxMechs();

		/// <summary>
		/// Sets the configuration of a given mech.
		/// </summary>
		/// <param name="mechNo">Mech number</param>
		/// <param name="config">Mech configuration. A null value will remove the mech.</param>
		public void SetMech(int mechNo, PinMameMechConfig? config = null)
		{
			PinMameApi.Status status;

			if (config.HasValue)
			{
				var tmpConfig = (PinMameMechConfig)config;

				var mechConfig = new PinMameApi.MechConfig();
				mechConfig.sol1 = tmpConfig.Sol1;
				mechConfig.sol2 = tmpConfig.Sol2;
				mechConfig.type = (int)tmpConfig.Type;
				mechConfig.length = tmpConfig.Length;
				mechConfig.steps = tmpConfig.Steps;
				mechConfig.initialPos = tmpConfig.InitialPos;

				mechConfig.sw = new PinMameApi.MechSwitchConfig[PinMameApi.MaxMechSwitches];

				var index = 0;

				foreach(var switchConfig in tmpConfig.SwitchList)
				{
					mechConfig.sw[index].swNo = switchConfig.SwNo;
					mechConfig.sw[index].startPos = switchConfig.StartPos;
					mechConfig.sw[index].endPos = switchConfig.EndPos;
					mechConfig.sw[index].pulse = switchConfig.Pulse;

					index++;
				}

				status = PinMameApi.SetMech(mechNo, ref mechConfig);
			}
			else
			{
				status = PinMameApi.SetMech(mechNo, IntPtr.Zero);
			}

			if (status != PinMameApi.Status.OK)
			{
				throw new InvalidOperationException($"Unable to set mech, status={status}");
			}
		}
	}
}
