using System;
using System.Collections.Generic;
using System.Text;
using Logger;

namespace EbstoreAgent
{
    public static class AgentLogger
    {
        private static Log InitLog()
        {
            Log log = new Log();
            log.Source = "EbstoreAgent";
            log.Service = "EbstoreAgent";
            log.HostName = String.IsNullOrEmpty(Settings.MachineId) || Settings.MachineId == "" ? Environment.MachineName : Settings.MachineId;
            log.Version = "beta";
            log.Attributes = new Dictionary<string, string>();
            return log;
        }

        public static void LogCommand(string command, string msg = null)
        {
            Log log = InitLog();
            log.LogLevel = Log.LogLevels.Info;
            log.StatusCode = 100;
            log.Message = String.IsNullOrEmpty(msg) ? null : "msg";
            log.Attributes.Add("command", command);
            log.Attributes.Add("event_id", "command-received");
            LogHandler.WriteLogAsync(log);
        }

        public static void LogInfo(string eventId, string msg = null, Dictionary<string,int> counts = null)
        {
            Log log = InitLog();
            log.LogLevel = Log.LogLevels.Info;
            log.Attributes.Add("event_id", eventId);
            log.StatusCode = 800;
            if (String.IsNullOrEmpty(msg) == false)
            {
                log.Message = msg;
            }
            if (counts != null)
            {
                log.Counters = counts;
            }
            LogHandler.WriteLogAsync(log);
        }

        public static void LogError(string eventId, string msg, int errorCode = 801, string stackTrace = null)
        {
            Log log = InitLog();
            log.LogLevel = Log.LogLevels.Error;
            log.Attributes.Add("event_id", eventId);
            log.StatusCode = errorCode;
            log.Message = msg;
            if (String.IsNullOrEmpty(stackTrace) == false)
            {
                log.StackTrace = stackTrace;
            }
            LogHandler.WriteLogAsync(log);
        }
    }
}
