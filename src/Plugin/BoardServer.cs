using System;
using NOStrategicOverlay.Core;
using NuclearOption.ModdingApi;

namespace NOStrategicOverlay
{
    /// <summary>
    /// The host's server command, through which clients with the mod read and claim tasks. The game keeps
    /// mod commands for as long as it runs and offers them on every server it starts, so this is registered
    /// once. An unmodded player sees only its name in /help.
    /// </summary>
    internal static class BoardServer
    {
        public const string Command = "nso";

        /// <summary>Who holds the boards.</summary>
        internal static AdvisorHost Host;

        private static bool logged;

        public static void Register()
        {
            ChatCommandCallback callback = Answer;
            if (!ChatCommands.RegisterServerCommand(Command, "Commander tasks, used by the mod", callback))
                Plugin.Log.LogWarning("Clients get no tasks: /" + Command + " is taken");
        }

        /// <summary>
        /// Called by the game on the main thread. Errors cost nothing: a cost counts toward a kick.
        /// </summary>
        private static ChatCommandResult Answer(ChatCommandRequest request)
        {
            try
            {
                var reply = Host == null
                    ? BoardCommands.Execute(null, null, request.RawArgs, 0f)
                    : Host.Answer(request.Sender, request.RawArgs);
                return reply.Ok ? ChatCommandResult.Ok(reply.Message) : ChatCommandResult.Error(0, reply.Message);
            }
            catch (Exception e)
            {
                if (!logged)
                    Plugin.Log.LogError("/" + Command + " failed: " + e);
                logged = true;
                // Still in the mod's own form, or the client would take the host for one without the mod.
                return ChatCommandResult.Error(0, BoardWire.Error("fail"));
            }
        }
    }
}
