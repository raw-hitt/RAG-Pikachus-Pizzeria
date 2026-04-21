using Microsoft.AspNetCore.Mvc;
using Pikachu.Service;

namespace Pikachu.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class CommunicationController : ControllerBase
    {
        private readonly CommnuicationService _communicationService;
        private readonly ILoggerService _logger;

        public CommunicationController(ILoggerService logger = null)
        {
            _logger = logger ?? new LoggerService();
            _communicationService = new CommnuicationService(_logger);
        }

        /// <summary>
        /// Ask a question and get an answer based on the trained RAG model
        /// </summary>
        /// <param name="request">Request containing the question</param>
        /// <returns>Response with the generated answer</returns>
        [HttpPost("ask-question")]
        public async Task<IActionResult> AskQuestion([FromBody] AskQuestionRequest request)
        {
            try
            {
                _logger.LogInfo("Received AskQuestion request");

                if (string.IsNullOrWhiteSpace(request?.Question))
                {
                    _logger.LogWarning("Question is missing or empty in request");
                    return BadRequest(new
                    {
                        success = false,
                        error = "Question cannot be null or empty"
                    });
                }

                _logger.LogInfo($"Processing question: {request.Question}");

                var answer = await _communicationService.AskQuestionAsync(request.Question);

                _logger.LogSuccess("Question processed successfully");

                return Ok(new
                {
                    success = true,
                    question = request.Question,
                    answer = answer,
                    timestamp = DateTime.UtcNow
                });
            }
            catch (ArgumentException ex)
            {
                _logger.LogError($"Invalid argument: {ex.Message}");
                return BadRequest(new
                {
                    success = false,
                    error = ex.Message
                });
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError($"HTTP request error: {ex.Message}");
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    success = false,
                    error = "The LLM service (Ollama) is currently unavailable. Please try again later."
                });
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogError($"Invalid operation: {ex.Message}");
                return StatusCode(StatusCodes.Status502BadGateway, new
                {
                    success = false,
                    error = "LLM service returned an invalid response"
                });
            }
            catch (Exception ex)
            {
                _logger.LogError($"Unexpected error in AskQuestion: {ex.Message}");
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    success = false,
                    error = "An unexpected error occurred while processing your question",
                    details = ex.Message
                });
            }
        }

        /// <summary>
        /// Health check endpoint for the communication service
        /// </summary>
        /// <returns>Status of the communication service</returns>
        [HttpGet("health")]
        public IActionResult HealthCheck()
        {
            try
            {
                _logger.LogInfo("Health check requested");
                return Ok(new
                {
                    success = true,
                    status = "healthy",
                    service = "Communication Service",
                    timestamp = DateTime.UtcNow
                });
            }
            catch (Exception ex)
            {
                _logger.LogError($"Health check failed: {ex.Message}");
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    success = false,
                    status = "unhealthy",
                    error = ex.Message
                });
            }
        }
    }

    /// <summary>
    /// Request model for asking questions
    /// </summary>
    public class AskQuestionRequest
    {
        /// <summary>
        /// The question to ask the RAG system
        /// </summary>
        public string Question { get; set; }
    }

    /// <summary>
    /// Response model for question-answer
    /// </summary>
    public class AskQuestionResponse
    {
        /// <summary>
        /// Indicates if the request was successful
        /// </summary>
        public bool Success { get; set; }

        /// <summary>
        /// The original question asked
        /// </summary>
        public string Question { get; set; }

        /// <summary>
        /// The generated answer from the RAG system
        /// </summary>
        public string Answer { get; set; }

        /// <summary>
        /// UTC timestamp of when the response was generated
        /// </summary>
        public DateTime Timestamp { get; set; }
    }
}
