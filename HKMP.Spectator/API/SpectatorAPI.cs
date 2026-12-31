using System;
using System.Collections.Generic;
using System.Threading;
using HKMP.Spectator.Client;
using Modding;

namespace HKMP.Spectator.API
{
    public enum SpectatorMode
    {
        None = 0,
        Free = 1,
        Round = 2
    }

    public sealed class SpectatorStateChangedEventArgs : EventArgs
    {
        public bool IsSpectating { get; private set; }
        public SpectatorMode PreviousMode { get; private set; }
        public SpectatorMode CurrentMode { get; private set; }

        internal SpectatorStateChangedEventArgs(
            bool isSpectating,
            SpectatorMode previousMode,
            SpectatorMode currentMode)
        {
            IsSpectating = isSpectating;
            PreviousMode = previousMode;
            CurrentMode = currentMode;
        }
    }

    public sealed class PlayerSpectatorStateChangedEventArgs : EventArgs
    {
        public ushort PlayerId { get; private set; }
        public bool IsSpectating { get; private set; }
        public SpectatorMode Mode { get; private set; }

        internal PlayerSpectatorStateChangedEventArgs(ushort playerId, SpectatorMode mode)
        {
            PlayerId = playerId;
            Mode = mode;
            IsSpectating = mode != SpectatorMode.None;
        }
    }

    public static class SpectatorAPI
    {
        private sealed class PendingCommand
        {
            public SpectatorController Controller;
            public Func<SpectatorController, bool> Execute;
        }

        private const int MaximumPendingCommands = 64;
        private static readonly object SyncRoot = new object();
        private static readonly Queue<PendingCommand> PendingCommands =
            new Queue<PendingCommand>();

        private static SpectatorController _controller;
        private static int _mainThreadId;
        private static bool _isSpectating;
        private static SpectatorMode _currentMode = SpectatorMode.None;
        private static readonly Dictionary<ushort, SpectatorMode> RemotePlayerModes =
            new Dictionary<ushort, SpectatorMode>();

        public static event EventHandler<SpectatorStateChangedEventArgs> OnSpectatorStateChanged;
        public static event EventHandler<PlayerSpectatorStateChangedEventArgs> OnPlayerSpectatorStateChanged;

        public static bool IsSpectating
        {
            get
            {
                lock (SyncRoot)
                {
                    return _isSpectating;
                }
            }
        }

        public static SpectatorMode CurrentMode
        {
            get
            {
                lock (SyncRoot)
                {
                    return _currentMode;
                }
            }
        }

        public static bool IsPlayerSpectating(ushort playerId)
        {
            lock (SyncRoot)
            {
                SpectatorMode mode;
                return RemotePlayerModes.TryGetValue(playerId, out mode) &&
                       mode != SpectatorMode.None;
            }
        }

        public static SpectatorMode GetPlayerMode(ushort playerId)
        {
            lock (SyncRoot)
            {
                SpectatorMode mode;
                return RemotePlayerModes.TryGetValue(playerId, out mode)
                    ? mode
                    : SpectatorMode.None;
            }
        }

        public static bool FollowPlayer(ushort playerId)
        {
            return Dispatch(delegate(SpectatorController controller)
            {
                return controller.TryFollowPlayer(playerId);
            });
        }

        public static bool SetFreeCamera()
        {
            return Dispatch(delegate(SpectatorController controller)
            {
                return controller.TrySetFreeCamera();
            });
        }

        public static bool ExitSpectator()
        {
            if (SpectatorClientAddon.ExitLocked) return false;
            return Dispatch(delegate(SpectatorController controller)
            {
                return controller.TryExitSpectator();
            });
        }

        internal static void BindController(SpectatorController controller)
        {
            if (controller == null)
            {
                return;
            }

            lock (SyncRoot)
            {
                _controller = controller;
                _mainThreadId = Thread.CurrentThread.ManagedThreadId;
                PendingCommands.Clear();
            }

            PublishState(
                controller,
                controller.ApiIsSpectating,
                controller.ApiCurrentMode);
        }

        internal static void UnbindController(SpectatorController controller)
        {
            lock (SyncRoot)
            {
                if (!ReferenceEquals(_controller, controller))
                {
                    return;
                }

                _controller = null;
                _mainThreadId = 0;
                PendingCommands.Clear();
            }
        }

        internal static void ProcessPendingCommands(SpectatorController controller)
        {
            if (controller == null)
            {
                return;
            }

            while (true)
            {
                PendingCommand command;
                lock (SyncRoot)
                {
                    if (!ReferenceEquals(_controller, controller) ||
                        PendingCommands.Count == 0)
                    {
                        return;
                    }

                    command = PendingCommands.Dequeue();
                }

                if (command == null || !ReferenceEquals(command.Controller, controller) ||
                    command.Execute == null)
                {
                    continue;
                }

                try
                {
                    command.Execute(controller);
                }
                catch (Exception exception)
                {
                    Logger.LogError(
                        "[HKMP.Spectator] External API command failed: " + exception);
                }
            }
        }

        internal static void PublishState(
            SpectatorController controller,
            bool isSpectating,
            HKMP.Spectator.Shared.SpectatorMode mode)
        {
            EventHandler<SpectatorStateChangedEventArgs> handlers;
            SpectatorStateChangedEventArgs eventArgs;

            SpectatorMode nextMode = ConvertMode(isSpectating, mode);
            lock (SyncRoot)
            {
                if (!ReferenceEquals(_controller, controller))
                {
                    return;
                }

                if (_isSpectating == isSpectating && _currentMode == nextMode)
                {
                    return;
                }

                SpectatorMode previousMode = _currentMode;
                _isSpectating = isSpectating;
                _currentMode = nextMode;
                handlers = OnSpectatorStateChanged;
                eventArgs = new SpectatorStateChangedEventArgs(
                    isSpectating,
                    previousMode,
                    nextMode);
            }

            if (handlers == null)
            {
                return;
            }

            Delegate[] subscribers = handlers.GetInvocationList();
            for (int i = 0; i < subscribers.Length; i++)
            {
                EventHandler<SpectatorStateChangedEventArgs> subscriber =
                    subscribers[i] as EventHandler<SpectatorStateChangedEventArgs>;
                if (subscriber == null)
                {
                    continue;
                }

                try
                {
                    subscriber(typeof(SpectatorAPI), eventArgs);
                }
                catch (Exception exception)
                {
                    Logger.LogError(
                        "[HKMP.Spectator] Spectator API state subscriber failed: " + exception);
                }
            }
        }

        internal static void PublishRemotePlayerState(
            ushort playerId,
            HKMP.Spectator.Shared.SpectatorMode sharedMode)
        {
            SpectatorMode mode = ConvertMode(sharedMode != HKMP.Spectator.Shared.SpectatorMode.None, sharedMode);
            EventHandler<PlayerSpectatorStateChangedEventArgs> handlers;
            lock (SyncRoot)
            {
                SpectatorMode previous;
                if (RemotePlayerModes.TryGetValue(playerId, out previous) && previous == mode)
                {
                    return;
                }

                if (mode == SpectatorMode.None)
                {
                    RemotePlayerModes.Remove(playerId);
                }
                else
                {
                    RemotePlayerModes[playerId] = mode;
                }

                handlers = OnPlayerSpectatorStateChanged;
            }

            RaisePlayerStateChanged(handlers, playerId, mode);
        }

        internal static void RemoveRemotePlayer(ushort playerId)
        {
            EventHandler<PlayerSpectatorStateChangedEventArgs> handlers;
            lock (SyncRoot)
            {
                if (!RemotePlayerModes.Remove(playerId))
                {
                    return;
                }

                handlers = OnPlayerSpectatorStateChanged;
            }

            RaisePlayerStateChanged(handlers, playerId, SpectatorMode.None);
        }

        private static void RaisePlayerStateChanged(
            EventHandler<PlayerSpectatorStateChangedEventArgs> handlers,
            ushort playerId,
            SpectatorMode mode)
        {
            if (handlers == null)
            {
                return;
            }

            PlayerSpectatorStateChangedEventArgs args =
                new PlayerSpectatorStateChangedEventArgs(playerId, mode);
            Delegate[] subscribers = handlers.GetInvocationList();
            for (int i = 0; i < subscribers.Length; i++)
            {
                EventHandler<PlayerSpectatorStateChangedEventArgs> subscriber =
                    subscribers[i] as EventHandler<PlayerSpectatorStateChangedEventArgs>;
                if (subscriber == null)
                {
                    continue;
                }

                try
                {
                    subscriber(typeof(SpectatorAPI), args);
                }
                catch (Exception exception)
                {
                    Logger.LogError(
                        "[HKMP.Spectator] Remote player state subscriber failed: " + exception);
                }
            }
        }

        private static SpectatorMode ConvertMode(
            bool isSpectating,
            HKMP.Spectator.Shared.SpectatorMode mode)
        {
            if (!isSpectating)
            {
                return SpectatorMode.None;
            }

            switch (mode)
            {
                case HKMP.Spectator.Shared.SpectatorMode.Free:
                    return SpectatorMode.Free;
                case HKMP.Spectator.Shared.SpectatorMode.Round:
                    return SpectatorMode.Round;
                default:
                    return SpectatorMode.None;
            }
        }

        private static bool Dispatch(Func<SpectatorController, bool> operation)
        {
            if (operation == null)
            {
                return false;
            }

            SpectatorController controller;
            lock (SyncRoot)
            {
                controller = _controller;
                if (controller == null)
                {
                    return false;
                }

                if (_mainThreadId != Thread.CurrentThread.ManagedThreadId)
                {
                    if (PendingCommands.Count >= MaximumPendingCommands)
                    {
                        return false;
                    }

                    PendingCommands.Enqueue(new PendingCommand
                    {
                        Controller = controller,
                        Execute = operation
                    });
                    return true;
                }
            }

            try
            {
                return operation(controller);
            }
            catch (Exception exception)
            {
                Logger.LogError(
                    "[HKMP.Spectator] External API command failed: " + exception);
                return false;
            }
        }
    }
}
