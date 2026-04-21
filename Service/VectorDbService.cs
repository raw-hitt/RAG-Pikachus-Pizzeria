using Npgsql;
using Pikachu.Models;
using System.Security.Cryptography.X509Certificates;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.parser;
using DocumentFormat.OpenXml.Packaging;
using CsvHelper;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Path = System.IO.Path;

namespace Pikachu.Service
{
    public class VectorDbService
    {
        private readonly string _connectionString =
    "Host=localhost;Port=5433;Username=postgres;Password=qazwsx@123;Database=ragdb";

        private readonly HttpClient _httpClient = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:11434")
        };

        private readonly ILoggerService _logger;

        public VectorDbService(ILoggerService logger = null)
        {
            _logger = logger ?? new LoggerService();
            InitializeVectorDbAsync().Wait(); // will check connection.
        }
        private async Task InitializeVectorDbAsync()
        {
            try
            {
                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                // 1. Ensure pgvector extension exists
                var createExtensionCmd = new NpgsqlCommand(
                    "CREATE EXTENSION IF NOT EXISTS vector;",
                    conn);

                await createExtensionCmd.ExecuteNonQueryAsync();

                // 2. Ensure table exists
                var createTableCmd = new NpgsqlCommand(@"
            CREATE TABLE IF NOT EXISTS documents (
                id SERIAL PRIMARY KEY,
                content TEXT,
                embedding VECTOR(1024),
                source TEXT
            );",
                    conn);

                await createTableCmd.ExecuteNonQueryAsync();

                _logger.LogSuccess("Vector DB initialized successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error initializing Vector DB: {ex.Message}");
                throw;
            }
        }

        //Read + Chunk Documents
        public List<Chunk> LoadAndChunkDocuments(string StoragePath)
        {
            var chunks = new List<Chunk>();

            try
            {
                var files = Directory.GetFiles(StoragePath);
                _logger.LogInfo($"Starting to load and chunk documents from: {StoragePath}. Found {files.Length} files.");

                foreach (var file in files)
                {
                    try
                    {
                        _logger.LogInfo($"Processing file: {Path.GetFileName(file)}");
                        string content = ExtractTextFromFile(file);

                        if (string.IsNullOrWhiteSpace(content))
                        {
                            _logger.LogWarning($"File {Path.GetFileName(file)} resulted in empty content after extraction");
                            continue;
                        }

                        // Clean the extracted text
                        content = CleanText(content);

                        var fileChunks = SplitIntoChunks(content);
                        _logger.LogInfo($"File {Path.GetFileName(file)} chunked into {fileChunks.Count} chunks");

                        foreach (var chunk in fileChunks)
                        {
                            chunks.Add(new Chunk
                            {
                                Id = Guid.NewGuid().ToString(),
                                Content = chunk,
                                SourceFile = Path.GetFileName(file)
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError($"Error processing file {Path.GetFileName(file)}: {ex.Message}");
                        // Continue processing other files
                        continue;
                    }
                }

                _logger.LogSuccess($"Successfully loaded and chunked documents. Total chunks: {chunks.Count}");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error in LoadAndChunkDocuments: {ex.Message}");
                throw;
            }

            return chunks;
        }

        private string ExtractTextFromFile(string filePath)
        {
            string extension = Path.GetExtension(filePath).ToLower();

            return extension switch
            {
                ".txt" => ExtractTextFromTxt(filePath),
                ".pdf" => ExtractTextFromPdf(filePath),
                ".docx" => ExtractTextFromDocx(filePath),
                ".csv" => ExtractTextFromCsv(filePath),
                _ => string.Empty
            };
        }

        private string ExtractTextFromTxt(string filePath)
        {
            return File.ReadAllText(filePath, Encoding.UTF8);
        }

        private string ExtractTextFromPdf(string filePath)
        {
            var sb = new StringBuilder();

            try
            {
                using (var reader = new PdfReader(filePath))
                {
                    _logger.LogInfo($"Extracting text from PDF: {Path.GetFileName(filePath)} ({reader.NumberOfPages} pages)");

                    for (int i = 1; i <= reader.NumberOfPages; i++)
                    {
                        var text = PdfTextExtractor.GetTextFromPage(reader, i);
                        sb.Append(text);
                        sb.Append(" ");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error extracting PDF text from {Path.GetFileName(filePath)}: {ex.Message}");
                throw;
            }

            return sb.ToString();
        }

        private string ExtractTextFromDocx(string filePath)
        {
            var sb = new StringBuilder();

            try
            {
                _logger.LogInfo($"Extracting text from DOCX: {Path.GetFileName(filePath)}");

                using (var doc = WordprocessingDocument.Open(filePath, false))
                {
                    var body = doc.MainDocumentPart.Document.Body;

                    foreach (var paragraph in body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>())
                    {
                        foreach (var text in paragraph.Descendants<DocumentFormat.OpenXml.Wordprocessing.Text>())
                        {
                            sb.Append(text.Text);
                        }
                        sb.Append(" ");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error extracting DOCX text from {Path.GetFileName(filePath)}: {ex.Message}");
                throw;
            }

            return sb.ToString();
        }

        private string ExtractTextFromCsv(string filePath)
        {
            var sb = new StringBuilder();

            try
            {
                _logger.LogInfo($"Extracting text from CSV: {Path.GetFileName(filePath)}");

                using (var reader = new StreamReader(filePath, Encoding.UTF8))
                using (var csv = new CsvReader(reader, CultureInfo.InvariantCulture))
                {
                    csv.Read();
                    csv.ReadHeader();

                    while (csv.Read())
                    {
                        foreach (var header in csv.HeaderRecord)
                        {
                            var value = csv.GetField(header);
                            if (!string.IsNullOrWhiteSpace(value))
                            {
                                sb.Append(value);
                                sb.Append(" ");
                            }
                        }
                        sb.Append("\n");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error extracting CSV text from {Path.GetFileName(filePath)}: {ex.Message}");
                throw;
            }

            return sb.ToString();
        }

        private string CleanText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;

            // Remove control characters and non-printable characters
            text = Regex.Replace(text, @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]", " ");

            // Remove common PDF artifacts and special symbols that add noise to embeddings
            text = Regex.Replace(text, @"[•·†‡°™®©℠€£¥¢ƒ¤§¶‖†‡‣⁎↵↓↑→←⇒⇐⇑⇓◄►★☆✓✗✘✔◇◆▪▫►◄║═╔╗╚╝╠╣╦╩╬├┤┬┴┼─│┌┐└┘├┤┬┴┼]", " ");

            // Remove URLs
            text = Regex.Replace(text, @"https?://\S+|www\.\S+", " ");

            // Remove email addresses
            text = Regex.Replace(text, @"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Z|a-z]{2,}\b", " ");

            // Remove extra punctuation that doesn't add semantic value (multiple consecutive punctuation marks)
            text = Regex.Replace(text, @"[!?;:]{2,}", ".");

            // Remove trailing/leading punctuation on words
            text = Regex.Replace(text, @"\b([!?;:.,\-])+", "");
            text = Regex.Replace(text, @"([!?;:.,\-])+\b", "");

            // Keep only alphanumeric, common punctuation for semantic meaning (. , ! ? : - ' "), and spaces
            text = Regex.Replace(text, @"[^a-zA-Z0-9\s\.\,\!\?\:\-\(\)\'\""]", " ");

            // Normalize multiple whitespaces to single space
            text = Regex.Replace(text, @"\s+", " ");

            // Remove isolated single letters and numbers (likely noise from PDF extraction)
            text = Regex.Replace(text, @"\b[a-zA-Z0-9]\b\s*", " ");

            // Remove extra spaces again after cleaning
            text = text.Trim();
            text = Regex.Replace(text, @"\s+", " ");

            return text;
        }

    
        private List<string> SplitIntoChunks(string text, int chunkSize = 300)
        {
            var chunks = new List<string>();

            for (int i = 0; i < text.Length; i += chunkSize)
            {
                chunks.Add(text.Substring(i, Math.Min(chunkSize, text.Length - i)));
            }

            return chunks;
        }

      
        public async Task AddToVectorDbAsync(List<Chunk> chunks)
        {
            foreach (var chunk in chunks)
            {
                var embedding = await GenerateEmbeddingAsync(chunk.Content);

                await StoreInPgDb(chunk, embedding);
            }
        }


        public async Task<float[]> GenerateEmbeddingAsync(string text)
        {
            // Input validation
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ArgumentException("Text cannot be null or empty for embedding generation", nameof(text));
            }

            // Truncate text if it exceeds token limit (approximate: ~8000 tokens for safety)
            // Rough estimate: 1 token ≈ 4 characters
            const int maxCharacters = 32000;
            if (text.Length > maxCharacters)
            {
                _logger.LogWarning($"Text truncated from {text.Length} to {maxCharacters} characters for embedding");
                text = text.Substring(0, maxCharacters);
            }

            var request = new
            {
                model = "mxbai-embed-large",
                prompt = text
            };

            int maxRetries = 3;
            int retryDelayMs = 1000;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    {
                        var response = await _httpClient.PostAsJsonAsync("/api/embeddings", request, cts.Token);

                        // Check for specific HTTP status codes
                        if (!response.IsSuccessStatusCode)
                        {
                            if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable ||
                                response.StatusCode == System.Net.HttpStatusCode.GatewayTimeout)
                            {
                                if (attempt < maxRetries - 1)
                                    {
                                        _logger.LogWarning($"Ollama service temporarily unavailable (attempt {attempt + 1}/{maxRetries}). Retrying in {retryDelayMs}ms...");
                                        await Task.Delay(retryDelayMs);
                                        retryDelayMs *= 2; // exponential backoff
                                        continue;
                                    }
                            }

                            string errorContent = await response.Content.ReadAsStringAsync();
                            throw new HttpRequestException($"Ollama API error ({response.StatusCode}): {errorContent}");
                        }

                        var result = await response.Content.ReadFromJsonAsync<EmbeddingResponse>();

                        if (result?.embedding == null || result.embedding.Length == 0)
                        {
                            throw new InvalidOperationException("Ollama returned empty or null embedding");
                        }

                        return result.embedding;
                    }
                }
                catch (OperationCanceledException)
                {
                    if (attempt < maxRetries - 1)
                    {
                        _logger.LogWarning($"Embedding request timeout (attempt {attempt + 1}/{maxRetries}). Retrying...");
                        await Task.Delay(retryDelayMs);
                        retryDelayMs *= 2;
                        continue;
                    }
                    throw new TimeoutException("Embedding generation request timed out after retries", new OperationCanceledException());
                }
                catch (Exception ex) when (attempt < maxRetries - 1 && IsTransientError(ex))
                {
                    _logger.LogWarning($"Transient error generating embedding (attempt {attempt + 1}/{maxRetries}): {ex.Message}. Retrying...");
                    await Task.Delay(retryDelayMs);
                    retryDelayMs *= 2;
                    continue;
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Error generating embedding: {ex.Message}");
                    throw;
                }
            }

            throw new InvalidOperationException("Failed to generate embedding after all retry attempts");
        }

        private bool IsTransientError(Exception ex)
        {
            // Identify transient errors that are worth retrying
            return ex is HttpRequestException ||
                   ex is IOException ||
                   (ex.InnerException is OperationCanceledException) ||
                   ex.Message.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
                   ex.Message.Contains("connection", StringComparison.OrdinalIgnoreCase);
        }

        private async Task StoreInPgDb(Chunk chunk, float[] embedding)
        {
            try
            {
                if (chunk == null)
                {
                    throw new ArgumentNullException(nameof(chunk), "Chunk cannot be null");
                }

                if (embedding == null || embedding.Length == 0)
                {
                    throw new ArgumentException("Embedding cannot be null or empty", nameof(embedding));
                }

                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                // Convert float array to pgvector format
                //string embeddingString = "[" + string.Join(",", embedding) + "]";

                var insertCmd = new NpgsqlCommand(
                    @"INSERT INTO documents (content, embedding, source) 
                      VALUES (@content, @embedding, @source)", conn);

                insertCmd.Parameters.AddWithValue("@content", chunk.Content ?? "");
                insertCmd.Parameters.AddWithValue("@embedding", embedding);
                insertCmd.Parameters.AddWithValue("@source", chunk.SourceFile ?? "");

                await insertCmd.ExecuteNonQueryAsync();

                _logger.LogInfo($"Successfully stored chunk from {chunk.SourceFile} in database");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error storing chunk in PostgreSQL database: {ex.Message}");
                throw;
            }
        }

        public async Task TrainModel(string storagePath)
        {
            try
            {
                _logger.LogInfo($"Starting TrainModel process for path: {storagePath}");

                if (!Directory.Exists(storagePath))
                {
                    throw new DirectoryNotFoundException($"Storage path not found: {storagePath}");
                }

                // Step 1: Load and chunk documents
                _logger.LogInfo("Step 1: Loading and chunking documents...");
                var chunks = LoadAndChunkDocuments(storagePath);

                if (chunks == null || chunks.Count == 0)
                {
                    _logger.LogWarning("No chunks generated from documents");
                    return;
                }

                _logger.LogSuccess($"Step 1 completed: Generated {chunks.Count} chunks");

                // Step 2: Generate embeddings and store in database
                _logger.LogInfo($"Step 2: Generating embeddings for {chunks.Count} chunks...");

                int successCount = 0;
                int failureCount = 0;

                for (int i = 0; i < chunks.Count; i++)
                {
                    try
                    {
                        _logger.LogInfo($"Processing chunk {i + 1}/{chunks.Count}");

                        var embedding = await GenerateEmbeddingAsync(chunks[i].Content);
                        await StoreInPgDb(chunks[i], embedding);

                        successCount++;

                        // Log progress every 10 chunks
                        if ((i + 1) % 10 == 0)
                        {
                            _logger.LogInfo($"Progress: {i + 1}/{chunks.Count} chunks processed successfully");
                        }
                    }
                    catch (Exception ex)
                    {
                        failureCount++;
                        _logger.LogError($"Failed to process chunk {i + 1}: {ex.Message}");
                        // Continue with next chunk instead of stopping
                        continue;
                    }
                }

                _logger.LogSuccess($"Step 2 completed: Successfully stored {successCount} chunks, {failureCount} failed");
                _logger.LogSuccess($"TrainModel process completed. Total stored: {successCount}/{chunks.Count}");
            }
            catch (Exception ex)
            {
                _logger.LogError($"TrainModel process failed: {ex.Message}");
                throw;
            }
        }
    }
}
