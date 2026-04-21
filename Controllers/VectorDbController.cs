using Microsoft.AspNetCore.Mvc;
using Pikachu.Models;
using Pikachu.Service;

namespace Pikachu.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class VectorDbController : ControllerBase
    {
        private readonly VectorDbService _vectorDbService;
        private readonly ILoggerService _logger;

        public VectorDbController(ILoggerService logger = null)
        {
            _logger = logger ?? new LoggerService();
            _vectorDbService = new VectorDbService(_logger);
        }

        [HttpPost("load-and-chunk")]
        public IActionResult LoadAndChunkDocuments([FromBody] LoadDocumentsRequest request)
        {
            try
            {
                _logger.LogInfo("Received LoadAndChunkDocuments request");

                if (string.IsNullOrWhiteSpace(request?.StoragePath))
                {
                    _logger.LogWarning("StoragePath is missing from request");
                    return BadRequest(new { error = "StoragePath is required" });
                }

                if (!Directory.Exists(request.StoragePath))
                {
                    _logger.LogWarning($"Storage path not found: {request.StoragePath}");
                    return NotFound(new { error = "Storage path not found" });
                }

                var chunks = _vectorDbService.LoadAndChunkDocuments(request.StoragePath);

                if (chunks == null || chunks.Count == 0)
                {
                    _logger.LogWarning("No chunks returned from LoadAndChunkDocuments");
                    return NoContent();
                }

                _logger.LogSuccess($"LoadAndChunkDocuments completed. Returning {chunks.Count} chunks");
                return Ok(new
                {
                    success = true,
                    message = $"Successfully loaded and chunked {chunks.Count} chunks",
                    chunkCount = chunks.Count,
                    chunks = chunks
                });
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogError($"Unauthorized access: {ex.Message}");
                return Forbid();
            }
            catch (IOException ex)
            {
                _logger.LogError($"IO error reading files: {ex.Message}");
                return StatusCode(StatusCodes.Status500InternalServerError, 
                    new { error = "Error reading files: " + ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError($"Unexpected error in LoadAndChunkDocuments: {ex.Message}");
                return StatusCode(StatusCodes.Status500InternalServerError, 
                    new { error = "An unexpected error occurred: " + ex.Message });
            }
        }

        [HttpPost("train-model")]
        public async Task<IActionResult> TrainModelEndpoint([FromBody] TrainModelRequest request)
        {
            try
            {
                _logger.LogInfo("Received TrainModel request");

                if (string.IsNullOrWhiteSpace(request?.StoragePath))
                {
                    _logger.LogWarning("StoragePath is missing from TrainModel request");
                    return BadRequest(new { error = "StoragePath is required" });
                }

                if (!Directory.Exists(request.StoragePath))
                {
                    _logger.LogWarning($"Storage path not found for TrainModel: {request.StoragePath}");
                    return NotFound(new { error = "Storage path not found" });
                }

                await _vectorDbService.TrainModel(request.StoragePath);

                _logger.LogSuccess("TrainModel endpoint completed successfully");
                return Ok(new
                {
                    success = true,
                    message = "Model training completed successfully. Documents processed and stored in database."
                });
            }
            catch (DirectoryNotFoundException ex)
            {
                _logger.LogError($"Directory not found: {ex.Message}");
                return NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error in TrainModel endpoint: {ex.Message}");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new { error = "An error occurred during model training: " + ex.Message });
            }
        }
    }

    public class LoadDocumentsRequest
    {
        public string StoragePath { get; set; }
    }

    public class TrainModelRequest
    {
        public string StoragePath { get; set; }
    }
}
