using System.IO.Compression;
using System.Text.Json;

namespace GodotUpdater;

class Program
{
    // Config class matching the JSON structure
    public class AppConfig
    {
        public string TargetDir { get; set; }
        public string CacheRootDir { get; set; }
        public string DownloadUrlBase { get; set; }
        public string DownloadFile { get; set; }
        public string TempDirName { get; set; }
    }

    static async Task Main()
    {
        try
        {
            await MainLogic();
            Console.WriteLine("Complete!");
        }
        catch (Exception ex)
        {
            // Этот блок сработает, если возникнет ЛЮБАЯ ошибка
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("\n=========================================");
            Console.WriteLine("           CRITICAL ERROR");
            Console.WriteLine("=========================================");
            Console.WriteLine(ex.ToString()); // Выводим полный текст ошибки
            Console.ResetColor();
        }
        finally
        {
            // Этот блок выполнится ВСЕГДА, даже если была ошибка
            Console.WriteLine("Press any key to exit...");
            Console.ReadKey();
        }
    }

    static async Task MainLogic()
    {
        Console.WriteLine("=========================================");
        Console.WriteLine("              Godot Updater");
        Console.WriteLine("=========================================");

        // 1. Load Configuration
        string configPath = "config.json";
        if (!File.Exists(configPath))
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Error: Config file '{configPath}' not found.");
            Console.ResetColor();
            return;
        }

        string jsonString = File.ReadAllText(configPath);
        AppConfig config = JsonSerializer.Deserialize<AppConfig>(jsonString);
        
        // Resolve Temp Path
        string tempDir = Path.Combine(Path.GetTempPath(), config.TempDirName);
        string zipPath = Path.Combine(tempDir, config.DownloadFile);

        try
        {
            // 2. Request Version
            Console.WriteLine("You can see last godot version here: https://godotengine.org");
            Console.Write("Enter Godot version (e.g., 4.5.1): ");
            string version = Console.ReadLine()?.Trim();

            if (string.IsNullOrEmpty(version))
            {
                Console.WriteLine("Version cannot be empty.");
                return;
            }

            // Construct URL
            // Note: The original script logic implies a query string download format
            string fullUrl = $"{config.DownloadUrlBase}?version={version}&flavor=stable&slug=mono_win64.zip&platform=windows.64";
            
            Console.WriteLine($"Target URL: {fullUrl}");

            // 3. Prepare Environment
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            Directory.CreateDirectory(tempDir);

            // 4. Download File
            Console.WriteLine("Downloading...");
            using (HttpClient client = new HttpClient())
            {
                // Increase timeout for large files
                client.Timeout = TimeSpan.FromMinutes(10);
                using (var stream = await client.GetStreamAsync(fullUrl))
                using (var fileStream = new FileStream(zipPath, FileMode.CreateNew))
                {
                    await stream.CopyToAsync(fileStream);
                }
            }
            Console.WriteLine("Download complete.");

            // 5. Extract and Replace
            Console.WriteLine($"Cleaning target directory: {config.TargetDir}");
            if (Directory.Exists(config.TargetDir))
            {
                Directory.Delete(config.TargetDir, true);
            }
            Directory.CreateDirectory(config.TargetDir);

            Console.WriteLine("Extracting archive...");
            // Extract to a subfolder in temp first to handle the internal folder structure
            string extractPath = Path.Combine(tempDir, "Extracted");
            ZipFile.ExtractToDirectory(zipPath, extractPath);

            // Find the inner folder (e.g., Godot_v4.5.1-stable_mono_win64)
            string[] subDirectories = Directory.GetDirectories(extractPath);
            string sourceFolder = extractPath; // Default to root if no subfolder
            
            if (subDirectories.Length == 1)
            {
                sourceFolder = subDirectories[0];
                Console.WriteLine($"Found internal folder: {Path.GetFileName(sourceFolder)}");
            }

            // Move files from the internal folder to TargetDir
            Console.WriteLine("Moving files to Program Files...");
            MoveDirectoryContents(sourceFolder, config.TargetDir);

            // 6. Rename Executables
            Console.WriteLine("Renaming executables...");
            RenameExecutables(config.TargetDir);

            // 7. Clear Cache
            Console.WriteLine($"Cleaning .godot cache in {config.CacheRootDir}...");
            CleanCache(config.CacheRootDir);

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("\nSuccess! Godot updated.");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\nCRITICAL ERROR: {ex.Message}");
            Console.ResetColor();
        }
        finally
        {
            // Cleanup Temp
            if (Directory.Exists(tempDir))
            {
                Console.WriteLine("Cleaning up temp files...");
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"\nError while recursive delete {tempDir}: {ex.Message}");
                    Console.ResetColor();
                }
            }
        }
    }

    static void MoveDirectoryContents(string source, string target)
    {
        // Copy all files
        foreach (string newPath in Directory.GetFiles(source, "*.*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(source, newPath);
            string targetPath = Path.Combine(target, relativePath);
            
            // Create sub-directory if needed
            string targetDir = Path.GetDirectoryName(targetPath);
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

            File.Move(newPath, targetPath);
        }
    }

    static void RenameExecutables(string targetDir)
    {
        // Pattern: Godot_v*.exe
        var files = Directory.GetFiles(targetDir, "Godot_v*.exe");

        foreach (var file in files)
        {
            string fileName = Path.GetFileName(file);
            string destFileName;

            if (fileName.Contains("_console.exe"))
            {
                destFileName = "Godot_console.exe";
            }
            else
            {
                destFileName = "Godot.exe";
            }

            string destPath = Path.Combine(targetDir, destFileName);
            
            // Delete if exists (should not happen on clean install, but safety first)
            if (File.Exists(destPath)) File.Delete(destPath);

            File.Move(file, destPath);
            Console.WriteLine($"Renamed: {fileName} -> {destFileName}");
        }
    }

    static void CleanCache(string rootDir)
    {
        if (!Directory.Exists(rootDir))
        {
            Console.WriteLine("Cache root directory not found. Skipping.");
            return;
        }

        // GetDirectories is not recursive for finding folder names specifically,
        // so we iterate recursively manually or use SearchOption.AllDirectories
        try
        {
            var dirs = Directory.GetDirectories(rootDir, ".godot", SearchOption.AllDirectories);
            foreach (var dir in dirs)
            {
                try
                {
                    Directory.Delete(dir, true);
                    Console.WriteLine($"Deleted cache: {dir}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to delete {dir}: {ex.Message}");
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine("Error: Access denied while scanning for cache folders.");
        }
    }
}