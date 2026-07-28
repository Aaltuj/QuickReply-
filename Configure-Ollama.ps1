[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

Write-Host ""
Write-Host "WriteMessageLLM - Ollama configuration" -ForegroundColor Cyan
Write-Host "Values will be saved as environment variables for your Windows user."
Write-Host ""

$secureApiKey = Read-Host "Ollama API key (input is hidden)" -AsSecureString
if ($secureApiKey.Length -eq 0) {
    throw "An Ollama API key is required for Ollama Cloud."
}

$defaultModel = "gpt-oss:20b"
$model = Read-Host "Model [$defaultModel]"
if ([string]::IsNullOrWhiteSpace($model)) {
    $model = $defaultModel
}

$defaultBaseUrl = "https://ollama.com/api/"
$baseUrl = Read-Host "API base URL [$defaultBaseUrl]"
if ([string]::IsNullOrWhiteSpace($baseUrl)) {
    $baseUrl = $defaultBaseUrl
}

$parsedBaseUrl = $null
if (-not [Uri]::TryCreate($baseUrl, [UriKind]::Absolute, [ref]$parsedBaseUrl)) {
    throw "The API base URL must be an absolute URL, such as $defaultBaseUrl"
}

$isSecureRemote = $parsedBaseUrl.Scheme -eq "https"
$isLocalDevelopment = $parsedBaseUrl.IsLoopback -and $parsedBaseUrl.Scheme -eq "http"
if (-not $isSecureRemote -and -not $isLocalDevelopment) {
    throw "Remote API URLs must use HTTPS. HTTP is allowed only for a loopback address."
}

if ($parsedBaseUrl.Query -or $parsedBaseUrl.Fragment) {
    throw "The API base URL cannot contain a query string or fragment."
}

if ([string]::IsNullOrWhiteSpace($model) -or $model.Length -gt 128) {
    throw "The model name must contain between 1 and 128 characters."
}

if (-not $baseUrl.EndsWith("/")) {
    $baseUrl += "/"
}

$apiKeyPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureApiKey)
try {
    $apiKey = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($apiKeyPointer)

    [Environment]::SetEnvironmentVariable(
        "OLLAMA_API_KEY",
        $apiKey,
        [EnvironmentVariableTarget]::User)
}
finally {
    if ($apiKeyPointer -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($apiKeyPointer)
    }

    $apiKey = $null
    $secureApiKey.Dispose()
}

[Environment]::SetEnvironmentVariable(
    "OLLAMA_MODEL",
    $model.Trim(),
    [EnvironmentVariableTarget]::User)

[Environment]::SetEnvironmentVariable(
    "OLLAMA_BASE_URL",
    $baseUrl.Trim(),
    [EnvironmentVariableTarget]::User)

Write-Host ""
Write-Host "Configuration saved successfully." -ForegroundColor Green
Write-Host "  OLLAMA_API_KEY: configured (value hidden)"
Write-Host "  OLLAMA_MODEL: $($model.Trim())"
Write-Host "  OLLAMA_BASE_URL: $($baseUrl.Trim())"
Write-Host ""
Write-Host "Completely exit and restart PowerToys before using WriteMessageLLM." -ForegroundColor Yellow
