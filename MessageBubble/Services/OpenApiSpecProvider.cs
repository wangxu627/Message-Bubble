using System.Text.Json;

namespace MessageBubble.Services;

public static class OpenApiSpecProvider
{
    private static readonly JsonSerializerOptions IndentedOptions = new()
    {
        WriteIndented = true
    };

    public static string GetOpenApiJson(string serverUrl)
    {
        var spec = new
        {
            openapi = "3.0.3",
            info = new
            {
                title = "MessageBubble Local Push API",
                version = "1.1.0",
                description = "Standard RESTful API for pushing categorized notifications, managing display state, and controlling desktop edge-docking on MessageBubble. All routes also accept the /api/v1/* alias."
            },
            servers = new[]
            {
                new { url = serverUrl, description = "Active MessageBubble HTTP Endpoint" }
            },
            paths = new Dictionary<string, object>
            {
                ["/api/health"] = new
                {
                    get = new
                    {
                        summary = "Health & status check",
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Service is healthy" }
                        }
                    }
                },
                ["/api/info"] = new
                {
                    get = new
                    {
                        summary = "Server capabilities, supported levels, and limits",
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Capability metadata" }
                        }
                    }
                },
                ["/api/openapi.json"] = new
                {
                    get = new
                    {
                        summary = "OpenAPI 3.0.3 JSON specification",
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "OpenAPI document" }
                        }
                    }
                },
                ["/api/messages"] = new
                {
                    get = new
                    {
                        summary = "List currently displayed messages",
                        parameters = new object[]
                        {
                            new { name = "level", @in = "query", schema = new { type = "string", @enum = new[] { "debug", "info", "success", "warn", "error", "critical" } } },
                            new { name = "category", @in = "query", schema = new { type = "string" } },
                            new { name = "source", @in = "query", schema = new { type = "string" } },
                            new { name = "limit", @in = "query", schema = new { type = "integer", minimum = 1, maximum = 100 } }
                        },
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Filtered displayed message list" },
                            ["401"] = new { description = "Unauthorized when API Key is enabled" }
                        }
                    },
                    post = new
                    {
                        summary = "Push a single message (JSON, text/plain, or query params)",
                        requestBody = new
                        {
                            required = true,
                            content = new Dictionary<string, object>
                            {
                                ["application/json"] = new
                                {
                                    schema = new Dictionary<string, object> { ["$ref"] = "#/components/schemas/MessagePushRequest" }
                                },
                                ["text/plain"] = new
                                {
                                    schema = new { type = "string" }
                                }
                            }
                        },
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Message accepted" },
                            ["400"] = new { description = "Validation error" },
                            ["401"] = new { description = "Unauthorized" }
                        }
                    },
                    delete = new
                    {
                        summary = "Clear all or filtered displayed messages",
                        parameters = new object[]
                        {
                            new { name = "level", @in = "query", schema = new { type = "string" } },
                            new { name = "category", @in = "query", schema = new { type = "string" } },
                            new { name = "source", @in = "query", schema = new { type = "string" } }
                        },
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Messages cleared" },
                            ["401"] = new { description = "Unauthorized" }
                        }
                    }
                },
                ["/api/messages/batch"] = new
                {
                    post = new
                    {
                        summary = "Push a batch of up to 50 messages",
                        requestBody = new
                        {
                            required = true,
                            content = new Dictionary<string, object>
                            {
                                ["application/json"] = new
                                {
                                    schema = new Dictionary<string, object> { ["$ref"] = "#/components/schemas/MessageBatchRequest" }
                                }
                            }
                        },
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Batch processed" },
                            ["400"] = new { description = "Invalid batch payload or size" },
                            ["401"] = new { description = "Unauthorized" }
                        }
                    }
                },
                ["/api/messages/{id}"] = new
                {
                    delete = new
                    {
                        summary = "Remove a displayed message by id or dedupeKey",
                        parameters = new object[]
                        {
                            new { name = "id", @in = "path", required = true, schema = new { type = "string" } }
                        },
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Message removed" },
                            ["404"] = new { description = "Message not found" },
                            ["401"] = new { description = "Unauthorized" }
                        }
                    }
                },
                ["/api/window/dock"] = new
                {
                    get = new
                    {
                        summary = "Query current window dock and visibility state",
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Current dock status" },
                            ["401"] = new { description = "Unauthorized" }
                        }
                    },
                    post = new
                    {
                        summary = "Control window edge docking, auto-hide, expansion, and visibility",
                        requestBody = new
                        {
                            required = false,
                            content = new Dictionary<string, object>
                            {
                                ["application/json"] = new
                                {
                                    schema = new Dictionary<string, object> { ["$ref"] = "#/components/schemas/WindowDockRequest" }
                                }
                            }
                        },
                        responses = new Dictionary<string, object>
                        {
                            ["200"] = new { description = "Updated dock status" },
                            ["400"] = new { description = "Invalid dock edge" },
                            ["401"] = new { description = "Unauthorized" }
                        }
                    }
                }
            },
            components = new
            {
                securitySchemes = new Dictionary<string, object>
                {
                    ["BearerAuth"] = new { type = "http", scheme = "bearer" },
                    ["ApiKeyHeader"] = new { type = "apiKey", @in = "header", name = "X-API-Key" }
                },
                schemas = new Dictionary<string, object>
                {
                    ["MessagePushRequest"] = new
                    {
                        type = "object",
                        required = new[] { "message" },
                        properties = new Dictionary<string, object>
                        {
                            ["message"] = new { type = "string", maxLength = 4000, description = "Notification content (aliases: text, content)" },
                            ["level"] = new { type = "string", @enum = new[] { "debug", "info", "success", "warn", "error", "critical" }, @default = "info", description = "Severity level (aliases: type, severity)" },
                            ["title"] = new { type = "string", maxLength = 120 },
                            ["category"] = new { type = "string", maxLength = 32, example = "build" },
                            ["source"] = new { type = "string", maxLength = 48, example = "jenkins-ci", description = "Origin service/app (alias: app)" },
                            ["tags"] = new { type = "array", maxItems = 8, items = new { type = "string", maxLength = 24 } },
                            ["ttlSeconds"] = new { type = "integer", minimum = 1, maximum = 86400, description = "Auto-remove from display after N seconds (alias: ttl)" },
                            ["dedupeKey"] = new { type = "string", maxLength = 64, description = "In-place replacement key for progress/status updates" }
                        }
                    },
                    ["MessageBatchRequest"] = new
                    {
                        type = "object",
                        properties = new Dictionary<string, object>
                        {
                            ["items"] = new
                            {
                                type = "array",
                                minItems = 1,
                                maxItems = 50,
                                items = new Dictionary<string, object> { ["$ref"] = "#/components/schemas/MessagePushRequest" }
                            }
                        }
                    },
                    ["WindowDockRequest"] = new
                    {
                        type = "object",
                        properties = new Dictionary<string, object>
                        {
                            ["edge"] = new { type = "string", @enum = new[] { "none", "left", "right", "top", "bottom" } },
                            ["autoHide"] = new { type = "boolean" },
                            ["expanded"] = new { type = "boolean" },
                            ["visible"] = new { type = "boolean" }
                        }
                    }
                }
            }
        };

        return JsonSerializer.Serialize(spec, IndentedOptions);
    }
}
