<?php
declare(strict_types=1);

/*
 * NDE account verification for private live-match spectators.
 * Deploy beside board-auth.php. Uses the same HMAC bridge secret and nonce table.
 * No board ID is required and no board/account ownership is changed.
 */
header('Content-Type: application/json; charset=utf-8');
header('Cache-Control: no-store');

function respond(int $status, array $body): never
{
    http_response_code($status);
    echo json_encode($body, JSON_UNESCAPED_SLASHES);
    exit;
}

if (($_SERVER['REQUEST_METHOD'] ?? '') !== 'POST') {
    header('Allow: POST');
    respond(405, ['success' => false, 'error' => 'method_not_allowed']);
}
if (empty($_SERVER['HTTPS']) || strtolower((string)$_SERVER['HTTPS']) === 'off') {
    respond(400, ['success' => false, 'error' => 'https_required']);
}

$secret = getenv('NDE_MULTIPLAYER_HMAC_SECRET');
if (!is_string($secret) || strlen($secret) < 32) {
    error_log('NDE spectator auth HMAC secret is not configured.');
    respond(503, ['success' => false, 'error' => 'service_unavailable']);
}

$timestamp = $_SERVER['HTTP_X_NDE_TIMESTAMP'] ?? '';
$nonce = $_SERVER['HTTP_X_NDE_NONCE'] ?? '';
$signature = $_SERVER['HTTP_X_NDE_SIGNATURE'] ?? '';
$rawBody = file_get_contents('php://input');
if (!is_string($rawBody) || strlen($rawBody) > 8192 ||
    !ctype_digit($timestamp) || abs(time() - (int)$timestamp) > 300 ||
    !preg_match('/\A[A-Za-z0-9_-]{20,128}\z/', $nonce) ||
    !preg_match('/\A[a-f0-9]{64}\z/', $signature)) {
    respond(401, ['success' => false, 'error' => 'invalid_request']);
}
$path = parse_url($_SERVER['REQUEST_URI'] ?? '', PHP_URL_PATH);
if (!is_string($path) || $path === '') respond(401, ['success' => false, 'error' => 'invalid_request']);
$canonical = $timestamp . "\n" . $nonce . "\nPOST\n" . $path . "\n" . $rawBody;
$expected = hash_hmac('sha256', $canonical, $secret);
if (!hash_equals($expected, $signature)) respond(401, ['success' => false, 'error' => 'invalid_signature']);

try {
    $request = json_decode($rawBody, true, 16, JSON_THROW_ON_ERROR);
} catch (JsonException $e) {
    respond(400, ['success' => false, 'error' => 'invalid_json']);
}
$username = is_array($request) ? trim((string)($request['username'] ?? '')) : '';
$password = is_array($request) ? (string)($request['password'] ?? '') : '';
if ($username === '' || strlen($username) > 190 || $password === '' || strlen($password) > 1024) {
    respond(400, ['success' => false, 'error' => 'invalid_credentials']);
}

require dirname(__DIR__) . '/config.php';
if (!isset($conn) || !($conn instanceof mysqli)) {
    error_log('NDE spectator auth: config.php did not provide mysqli $conn.');
    respond(503, ['success' => false, 'error' => 'service_unavailable']);
}
mysqli_report(MYSQLI_REPORT_ERROR | MYSQLI_REPORT_STRICT);
try {
    $nonceStmt = $conn->prepare('INSERT INTO multiplayer_api_nonces (nonce) VALUES (?)');
    $nonceStmt->bind_param('s', $nonce);
    $nonceStmt->execute();
    $nonceStmt->close();
    $conn->query('DELETE FROM multiplayer_api_nonces WHERE created_at < UTC_TIMESTAMP() - INTERVAL 1 DAY LIMIT 500');

    $stmt = $conn->prepare(
        'SELECT id, user_id, user_name, user_pass
         FROM accounts WHERE user_name = ? AND user_activated = 1 LIMIT 1'
    );
    $stmt->bind_param('s', $username);
    $stmt->execute();
    $account = $stmt->get_result()->fetch_assoc();
    $stmt->close();

    if (!$account || !password_verify($password, (string)$account['user_pass'])) {
        respond(401, ['success' => false, 'error' => 'authentication_failed']);
    }
    respond(200, [
        'success' => true,
        'userId' => (string)$account['user_id'],
        'accountId' => (int)$account['id'],
        'username' => (string)$account['user_name']
    ]);
} catch (mysqli_sql_exception $e) {
    if ((int)$e->getCode() === 1062) respond(401, ['success' => false, 'error' => 'replayed_request']);
    error_log('NDE spectator auth database operation failed.');
    respond(503, ['success' => false, 'error' => 'service_unavailable']);
} catch (Throwable $e) {
    error_log('NDE spectator auth failed.');
    respond(503, ['success' => false, 'error' => 'service_unavailable']);
}
