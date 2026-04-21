using System.IO;
using System.Text;

namespace Pikachu.Service
{
    public interface ILoggerService
    {
        void Log(string message);
        void LogInfo(string message);
        void LogWarning(string message);
        void LogError(string message);
        void LogSuccess(string message);
        string GetLogFilePath();
    }

    public class LoggerService : ILoggerService
    {
        private readonly string _logFilePath;
        private readonly object _lockObject = new object();

        public LoggerService()
        {
            // Create logs directory in temp folder
            string tempPath = Path.Combine(Path.GetTempPath(), "Pikachu_Logs");

            if (!Directory.Exists(tempPath))
            {
                Directory.CreateDirectory(tempPath);
            }

            // Create a new log file with timestamp
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd");
            _logFilePath = Path.Combine(tempPath, $"pikachu_log_{timestamp}.txt");
        }

        public void Log(string message)
        {
            WriteLog($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}");
        }

        public void LogInfo(string message)
        {
            WriteLog($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] {message}");
        }

        public void LogWarning(string message)
        {
            WriteLog($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [⚠️ WARNING] {message}");
        }

        public void LogError(string message)
        {
            WriteLog($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [❌ ERROR] {message}");
        }

        public void LogSuccess(string message)
        {
            WriteLog($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [✅ SUCCESS] {message}");
        }

        public string GetLogFilePath()
        {
            return _logFilePath;
        }

        private void WriteLog(string message)
        {
            try
            {
                // Thread-safe file writing
                lock (_lockObject)
                {
                    using (var writer = new StreamWriter(_logFilePath, true, Encoding.UTF8))
                    {
                        writer.WriteLine(message);
                        writer.Flush();
                    }
                }

                // Also write to console for immediate visibility
                Console.WriteLine(message);
            }
            catch (Exception ex)
            {
                // Fallback to console if file write fails
                Console.WriteLine($"Failed to write to log file: {ex.Message}");
                Console.WriteLine(message);
            }
        }
    }
}
