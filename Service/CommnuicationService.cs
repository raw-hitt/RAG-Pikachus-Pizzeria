using Pikachu.Models;
using Npgsql;
using System.Net.Http.Json;

namespace Pikachu.Service
{
    public class CommnuicationService
    {
        private readonly string _connectionString =
   "Host=localhost;Port=5433;Username=postgres;Password=qazwsx@123;Database=ragdb";

        private readonly HttpClient _httpClient = new HttpClient
        {
            //BaseAddress = new Uri("http://localhost:11434")
        };

        private readonly ILoggerService _logger;

        public CommnuicationService(ILoggerService logger = null)
        {
            _logger = logger ?? new LoggerService();
        }

        public async Task<string> AskQuestionAsync(string question)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(question))
                {
                    throw new ArgumentException("Question cannot be null or empty", nameof(question));
                }

                _logger.LogInfo($"Processing question: {question}");

                // 1. Generate embedding for user query
                _logger.LogInfo("Step 1: Generating embedding for query...");
                VectorDbService vc = new VectorDbService(_logger);
                var queryEmbedding = await vc.GenerateEmbeddingAsync(question);
                _logger.LogSuccess("Embedding generated successfully");

                // 2. Search similar chunks from PostgreSQL
                _logger.LogInfo("Step 2: Searching for similar chunks in database...");
                var relevantChunks = await SearchSimilarChunksAsync(queryEmbedding);
                _logger.LogSuccess($"Found {relevantChunks.Count} relevant chunks");

                if (relevantChunks.Count == 0)
                {
                    _logger.LogWarning("No relevant chunks found for the question");
                    return "I don't have enough context to answer your question.";
                }

                // 3. Build context
                var context = string.Join("\n\n", relevantChunks);
                _logger.LogInfo($"Context built with {relevantChunks.Count} chunks");

                // 4. Create prompt
                var prompt = $@"
Answer the question based ONLY on the context below.

Context:
{context}

Question:
{question}
";

                _logger.LogInfo("Step 3: Sending prompt to Ollama LLM...");

                // 5. Send to Ollama (LLM)
                var request = new
                {
                    model = "llama3.2",
                    prompt = prompt,
                    stream = false
                };

                using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60)))
                {
                    var response = await _httpClient.PostAsJsonAsync("http://localhost:11434/api/generate", request, cts.Token);

                    if (!response.IsSuccessStatusCode)
                    {
                        string errorContent = await response.Content.ReadAsStringAsync();
                        throw new HttpRequestException($"Ollama API error ({response.StatusCode}): {errorContent}");
                    }

                    var result = await response.Content.ReadFromJsonAsync<OllamaResponse>();

                    if (string.IsNullOrWhiteSpace(result?.response))
                    {
                        throw new InvalidOperationException("Ollama returned empty response");
                    }

                    _logger.LogSuccess("Response generated successfully from LLM");
                    return result.response;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error in RAG pipeline: {ex.Message}");
                throw;
            }
        }

        private async Task<List<string>> SearchSimilarChunksAsync(float[] embedding)
        {
            var results = new List<string>();

            try
            {
                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                //var embeddingString = "[" + string.Join(",", embedding) + "]";

                var cmd = new NpgsqlCommand(@"
        SELECT content
        FROM documents
        ORDER BY embedding <-> @embedding::vector
        LIMIT 5;", conn);

                cmd.Parameters.AddWithValue("embedding", embedding);

                await using var reader = await cmd.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    results.Add(reader.GetString(0));
                }

                _logger.LogInfo($"Retrieved {results.Count} similar chunks from database");
                return results;
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error searching similar chunks: {ex.Message}");
                throw;
            }
        }
    }
}
