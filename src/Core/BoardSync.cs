using System;
using System.Collections.Generic;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// When a client asks the host for what: one request at a time, the board every few seconds, claims as
    /// they are made, less often after failures and never again after a refusal that is not the mod's.
    /// </summary>
    public class BoardSync
    {
        public const float PollSeconds = 5f;
        public const float MaxBackoffSeconds = 60f;
        public const float TimeoutSeconds = 15f;

        private readonly BoardClient client = new BoardClient();
        /// <summary>Task id to the command that waits to be sent.</summary>
        private readonly Dictionary<int, string> claims = new Dictionary<int, string>();
        private object session;
        /// <summary>The session the payments received belong to.</summary>
        private object paidSession;
        private float next;
        private float sentAt;
        /// <summary>The arguments awaiting a reply, or null.</summary>
        private string sent;
        private bool morePages;
        private bool stopped;
        private int failures;

        /// <summary>The last whole board of this game and side, or null.</summary>
        public BoardView View { get { return client.View; } }
        public bool Pending { get { return sent != null; } }
        /// <summary>The host has another version of the mod.</summary>
        public bool Mismatched { get; private set; }

        /// <summary>
        /// Call every frame. Returns the arguments to send now, or null. A reply to anything sent earlier is
        /// no longer wanted once this returns arguments or Pending is false.
        /// </summary>
        /// <param name="current">
        /// Stands for the game, side and host; null if there is no host with the mod to talk to.
        /// </param>
        public string Next(object current, float now)
        {
            if (!Equals(current, session))
                Restart(current, now);
            if (session == null || stopped)
                return null;
            if (sent != null)
            {
                if (now - sentAt > TimeoutSeconds)
                    Fail(now);
                return null;
            }
            if (!morePages && claims.Count > 0)
            {
                foreach (var claim in claims)
                {
                    claims.Remove(claim.Key);
                    return Send(claim.Value, now);
                }
            }
            return now < next ? null : Send(client.NextArgs, now);
        }

        /// <summary>The payments received since the last call.</summary>
        public List<PayNotice> TakePaid()
        {
            return client.TakePaid();
        }

        /// <summary>Claims the task, or gives it up if it is ours.</summary>
        public void Toggle(int id, bool mine)
        {
            if (session != null && !stopped)
                claims[id] = (mine ? "unclaim " : "claim ") + id;
        }

        /// <summary>The reply to what Next last returned.</summary>
        public void Receive(bool success, string message, float now)
        {
            if (sent == null)
                return;
            var state = sent.StartsWith("state", StringComparison.Ordinal);
            sent = null;
            message = message ?? "";
            if (!message.StartsWith(BoardWire.Prefix, StringComparison.Ordinal))
            {
                // The game's own refusal costs the sender, so it must not be asked for twice.
                if (!success)
                    Stop();
                else
                    BackOff(now);
                return;
            }
            if (!message.StartsWith(BoardWire.Prefix + BoardWire.Version + "|", StringComparison.Ordinal))
            {
                Mismatched = true;
                Stop();
                return;
            }
            if (!state)
            {
                // Done or refused, the board is what says so.
                failures = 0;
                next = now;
                return;
            }
            switch (client.Receive(message))
            {
                case PollResult.More:
                    morePages = true;
                    next = now;
                    break;
                case PollResult.Paid:
                    // Says they arrived, and reads the board.
                    morePages = false;
                    failures = 0;
                    next = now;
                    break;
                case PollResult.Updated:
                case PollResult.Unchanged:
                case PollResult.Changed:
                    Wait(now);
                    break;
                case PollResult.Error:
                    client.Reset();
                    BackOff(now);
                    break;
                default:
                    BackOff(now);
                    break;
            }
        }

        /// <summary>What Next last returned got no reply.</summary>
        public void Fail(float now)
        {
            if (sent == null)
                return;
            sent = null;
            // Ends the paging; the board stays.
            client.Receive(null);
            BackOff(now);
        }

        private string Send(string args, float now)
        {
            sent = args;
            sentAt = now;
            return args;
        }

        private void Wait(float now)
        {
            morePages = false;
            failures = 0;
            next = now + PollSeconds;
        }

        private void BackOff(float now)
        {
            morePages = false;
            failures++;
            next = now + (float)Math.Min(MaxBackoffSeconds, PollSeconds * Math.Pow(2, failures));
        }

        private void Stop()
        {
            stopped = true;
            claims.Clear();
            client.Reset();
        }

        private void Restart(object current, float now)
        {
            session = current;
            next = now;
            sent = null;
            morePages = false;
            stopped = false;
            Mismatched = false;
            failures = 0;
            claims.Clear();
            client.Reset();
            if (current != null && !Equals(current, paidSession))
            {
                paidSession = current;
                client.ForgetPaid();
            }
        }
    }
}
