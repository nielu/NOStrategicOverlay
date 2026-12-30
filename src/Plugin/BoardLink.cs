using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NOStrategicOverlay.Core;
using NuclearOption.Chat;
using NuclearOption.ModdingApi;
using NuclearOption.SavedMission;
using UnityEngine;

namespace NOStrategicOverlay
{
    /// <summary>
    /// A client's copy of its side's board, asked of the host. Nothing is sent to a host that does not offer
    /// the mod's command: the game would charge the client for an unknown one.
    /// </summary>
    internal class BoardLink
    {
        private readonly BoardSync sync = new BoardSync();
        private readonly HashSet<string> errors = new HashSet<string>();
        private UniTask<ChatCommandResult>.Awaiter awaiter;
        private bool waiting;
        private bool warned;
        private bool inSession;
        // What the session stands for.
        private object session;
        private ChatCommandManager manager;
        private double startTime;
        private string side;

        /// <summary>The last board from the host, or null.</summary>
        public BoardView View { get { return sync.View; } }

        private readonly RewardPopup popup;

        public BoardLink(RewardPopup popup)
        {
            this.popup = popup;
        }

        public void Toggle(TaskView task)
        {
            sync.Toggle(task.Id, task.Mine);
        }

        /// <summary>Call every frame.</summary>
        public void Update()
        {
            try
            {
                var now = Time.unscaledTime;
                var current = Session();
                // Once, not while there is none: on the host the popup's lines are the host's own.
                if (current == null && inSession)
                    popup.Clear();
                inSession = current != null;
                var args = sync.Next(current, now);
                if (args != null)
                    Send(args, now);
                else if (!sync.Pending)
                    waiting = false;
                if (waiting && awaiter.IsCompleted)
                    Take(now);
                foreach (var notice in sync.TakePaid())
                    popup.Add(notice);
                if (sync.Mismatched && !warned)
                {
                    warned = true;
                    Plugin.Log.LogWarning("No tasks: the host has another version of the mod");
                }
            }
            catch (Exception e)
            {
                LogOnce(e);
            }
        }

        /// <summary>
        /// The same object for as long as this client is on one side of one mission on one host with the mod;
        /// null while it is not.
        /// </summary>
        private object Session()
        {
            if (GameReader.IsHost || !MissionManager.IsRunning || MissionManager.CurrentMission == null
                || NetworkSceneSingleton<MissionManager>.i == null)
                return null;
            var current = NetworkSceneSingleton<ChatCommandManager>.i;
            ChatCommandDescriptor descriptor;
            if (current == null || !current.IsClient
                || !current.TryGetModServerCommandDescriptor(BoardServer.Command, out descriptor))
                return null;
            var local = AdvisorHost.LocalSide();
            if (local == null)
                return null;
            var start = NetworkSceneSingleton<MissionManager>.i.multiplayerStartTime;
            if (session == null || !ReferenceEquals(current, manager) || start != startTime || local != side)
            {
                session = new object();
                // What waits to be shown is from the game or side before.
                popup.Clear();
                manager = current;
                startTime = start;
                side = local;
            }
            return session;
        }

        private void Send(string args, float now)
        {
            waiting = false;
            try
            {
                // Throws when over the game's rate limit, and when the connection has just gone.
                awaiter = manager.CmdExecuteCommand(BoardServer.Command, args).GetAwaiter();
                waiting = true;
            }
            catch (Exception e)
            {
                sync.Fail(now);
                LogOnce(e);
            }
        }

        private void Take(float now)
        {
            waiting = false;
            ChatCommandResult result;
            try
            {
                result = awaiter.GetResult();
            }
            catch (Exception e)
            {
                sync.Fail(now);
                LogOnce(e);
                return;
            }
            sync.Receive(result.Success, result.Message, now);
        }

        private void LogOnce(Exception e)
        {
            if (errors.Add(e.Message))
                Plugin.Log.LogWarning("Tasks from the host: " + e);
        }
    }
}
