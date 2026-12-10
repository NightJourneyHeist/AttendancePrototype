#include "DebugLogger.h"

#include <WiFi.h>
#include <AsyncTCP.h>
#include <ESPAsyncWebServer.h>
#include <HTTPClient.h>

#include <freertos/FreeRTOS.h>
#include <freertos/task.h>
#include <freertos/queue.h>

#include <cstring>
#include <new>
#include <memory>

// =====================================================
// WIFI CONFIGURATION
// =====================================================

// Insert your Wi-Fi credentials locally.
const char* WIFI_SSID = "Nope :3";   
const char* WIFI_PASSWORD = "Send your own credentials >:( ";


// =====================================================
// SERVER CONFIGURATION
// =====================================================

AsyncWebServer esp32Server(80);

const char* LAPTOP_BASE_URL = "http://192.168.1.101:5134";

const size_t MAX_BODY_SIZE = 2048;

const uint8_t GET_QUEUE_SIZE = 4;
const uint8_t POST_QUEUE_SIZE = 4;


// =====================================================
// REQUEST BODY BUFFER
// =====================================================

struct RequestBodyBuffer
{
    bool tooLarge = false;

    char data[MAX_BODY_SIZE + 1] = {};
};


// Special marker for body-buffer allocation failure.
RequestBodyBuffer* const BODY_ALLOCATION_FAILED =
    reinterpret_cast<RequestBodyBuffer*>(1);


// =====================================================
// REQUEST JOB
// =====================================================

struct RequestJob
{
    // Weak pointer returned by request->pause().
    // This is the only request reference allowed
    // to leave the original HTTP callback.

    AsyncWebServerRequestPtr phoneRequest;

    bool isGet = false;

    char path[128] = {};
    char body[MAX_BODY_SIZE + 1] = {};

    char authorization[256] = {};
    char contentType[128] = {};
    char accept[128] = {};
};


// =====================================================
// FREERTOS OBJECTS
// =====================================================

QueueHandle_t getQueue = nullptr;
QueueHandle_t postQueue = nullptr;


// =====================================================
// FUNCTION DECLARATIONS
// =====================================================

void ConnectToWiFi();

void CopyString(
    char* destination,
    size_t destinationSize,
    const String& source
);

void HandleRequestBody(
    AsyncWebServerRequest* request,
    uint8_t* data,
    size_t len,
    size_t index,
    size_t total
);

void QueueGetRequest(AsyncWebServerRequest* request);

void QueuePostRequest(AsyncWebServerRequest* request);

void GET_Task(void* parameter);

void POST_Task(void* parameter);

void ForwardRequest(RequestJob* job);


// =====================================================
// SETUP
// =====================================================

void setup()
{
    Serial.begin(115200);
    delay(1000);

    DebugLogger::Begin();

    Serial.println();
    Serial.println("=================================");
    Serial.println("   ESP32 DUAL-CORE STARTING");
    Serial.println("=================================");


    // -------------------------------------------------
    // 1. Connect to Wi-Fi.
    // -------------------------------------------------

    ConnectToWiFi();


    // -------------------------------------------------
    // 2. Create GET and POST queues.
    // -------------------------------------------------

    // Each queue stores pointers to RequestJob objects.

    getQueue = xQueueCreate(
        GET_QUEUE_SIZE,
        sizeof(RequestJob*)
    );

    postQueue = xQueueCreate(
        POST_QUEUE_SIZE,
        sizeof(RequestJob*)
    );

    if (getQueue == nullptr || postQueue == nullptr)
    {
        Serial.println("[ESP32] ERROR: Queue creation failed!");
        return;
    }

    Serial.println("[ESP32] GET queue created.");
    Serial.println("[ESP32] POST queue created.");


    // -------------------------------------------------
    // 3. Create GET worker task.
    // -------------------------------------------------

    BaseType_t getTaskResult = xTaskCreatePinnedToCore(
        GET_Task,           // Task function
        "GET_Task",         // Task name
        8192,               // Stack size in bytes (Arduino-ESP32)
        nullptr,            // Parameters
        1,                  // Priority
        nullptr,            // Task handle
        0                   // Pin GET_Task to Core 0
    );


    // -------------------------------------------------
    // 4. Create POST worker task.
    // -------------------------------------------------

    BaseType_t postTaskResult = xTaskCreatePinnedToCore(
        POST_Task,          // Task function
        "POST_Task",        // Task name
        8192,               // Stack size in bytes (Arduino-ESP32)
        nullptr,            // Parameters
        1,                  // Priority
        nullptr,            // Task handle
        1                   // Pin POST_Task to Core 1
    );


    if (getTaskResult != pdPASS || postTaskResult != pdPASS)
    {
        Serial.println("[ESP32] ERROR: Task creation failed!");
        return;
    }

    Serial.println("[ESP32] GET task created and pinned to Core 0.");
    Serial.println("[ESP32] POST task created and pinned to Core 1.");
    Serial.println("[SYS] Core assignment: GET_Task -> Core 0 | POST_Task -> Core 1.");
    Serial.println("[SYS] Callback context receives/enqueues requests; pinned workers forward them.");


    // -------------------------------------------------
    // 5. Register HTTP routes.
    // -------------------------------------------------

    // Student registration.
    esp32Server.on(
        "/register",
        HTTP_POST,
        QueuePostRequest,
        nullptr,
        HandleRequestBody
    );


    // Submit attendance.
    esp32Server.on(
        "/attendance",
        HTTP_POST,
        QueuePostRequest,
        nullptr,
        HandleRequestBody
    );


    // Check attendance.
    esp32Server.on(
        "/attendance",
        HTTP_GET,
        QueueGetRequest
    );


    // -------------------------------------------------
    // 6. Handle unknown routes.
    // -------------------------------------------------

    esp32Server.onNotFound(
        [](AsyncWebServerRequest* request)
        {
            request->send(
                404,
                "application/json",
                "{\"message\":\"Route not found.\"}"
            );
        }
    );


    // -------------------------------------------------
    // 7. Start asynchronous server.
    // -------------------------------------------------

    esp32Server.begin();

    Serial.println("[ESP32] Async HTTP server started.");
    Serial.println("[ESP32] Waiting for phone requests...");
}


// =====================================================
// MAIN LOOP
// =====================================================

void loop()
{
    // AsyncWebServer handles networking independently.
    // No handleClient() call is necessary.

    // Keep serial debugging commands.

    if (Serial.available() > 0)
    {
        String command = Serial.readStringUntil('\n');
        command.trim();

        if (command.equals("GET_LOGS"))
        {
            DebugLogger::Get_Logs();
        }
        else if (command.equals("CLEAR_LOGS"))
        {
            DebugLogger::Clear_Logs();
        }
    }

    delay(10);
}


// =====================================================
// WIFI CONNECTION
// =====================================================

void ConnectToWiFi()
{
    WiFi.mode(WIFI_STA);

    WiFi.begin(
        WIFI_SSID,
        WIFI_PASSWORD
    );

    Serial.print("[ESP32] Connecting to Wi-Fi");

    while (WiFi.status() != WL_CONNECTED)
    {
        delay(500);
        Serial.print(".");
    }

    Serial.println();

    Serial.print("[ESP32] Board IP: ");
    Serial.println(WiFi.localIP());
}


// =====================================================
// STRING COPY HELPER
// =====================================================

void CopyString(
    char* destination,
    size_t destinationSize,
    const String& source
)
{
    if (destinationSize == 0)
        return;

    size_t copyLength = source.length();

    if (copyLength >= destinationSize)
    {
        copyLength = destinationSize - 1;
    }

    memcpy(
        destination,
        source.c_str(),
        copyLength
    );

    destination[copyLength] = '\0';
}


// =====================================================
// REQUEST BODY HANDLER
// =====================================================

void HandleRequestBody(
    AsyncWebServerRequest* request,
    uint8_t* data,
    size_t len,
    size_t index,
    size_t total
)
{
    // -------------------------------------------------
    // 1. Allocate body buffer on first chunk.
    // -------------------------------------------------

    if (index == 0)
    {
        RequestBodyBuffer* buffer =
            new (std::nothrow) RequestBodyBuffer();

        if (buffer == nullptr)
        {
            request->_tempObject = BODY_ALLOCATION_FAILED;

            Serial.println(
                "[ESP32] ERROR: Body allocation failed!"
            );

            return;
        }

        request->_tempObject = buffer;
    }


    // -------------------------------------------------
    // 2. Retrieve buffer.
    // -------------------------------------------------

    if (request->_tempObject == BODY_ALLOCATION_FAILED)
    {
        return;
    }

    RequestBodyBuffer* buffer =
        static_cast<RequestBodyBuffer*>(request->_tempObject);

    if (buffer == nullptr)
        return;


    // -------------------------------------------------
    // 3. Check body size.
    // -------------------------------------------------

    if (total > MAX_BODY_SIZE)
    {
        buffer->tooLarge = true;

        return;
    }


    // -------------------------------------------------
    // 4. Copy incoming body chunk.
    // -------------------------------------------------

    if (index + len <= MAX_BODY_SIZE)
    {
        memcpy(
            buffer->data + index,
            data,
            len
        );

        buffer->data[index + len] = '\0';
    }
}


// =====================================================
// QUEUE GET REQUEST
// =====================================================

void QueueGetRequest(AsyncWebServerRequest* request)
{
    // This callback runs in the async web-server context. The worker task
    // that processes the request is separately pinned to Core 0.
    const int callbackCore = xPortGetCoreID();

    Serial.println();
    Serial.printf("[RX][GET][callback core %d] Incoming request: %s\n",
                  callbackCore, request->url().c_str());

    // Allocate a job so the callback can hand the request to the GET worker.
    RequestJob* job = new (std::nothrow) RequestJob();

    if (job == nullptr)
    {
        Serial.println("[QUEUE][GET] ERROR: Could not allocate request job.");
        request->send(
            503,
            "application/json",
            "{\"message\":\"ESP32 could not allocate GET request.\"}"
        );
        return;
    }

    job->isGet = true;

    CopyString(job->path, sizeof(job->path), request->url());
    CopyString(job->authorization, sizeof(job->authorization), request->header("Authorization"));
    CopyString(job->contentType, sizeof(job->contentType), request->header("Content-Type"));
    CopyString(job->accept, sizeof(job->accept), request->header("Accept"));

    // Pause the phone-side request while a worker forwards it to the laptop.
    job->phoneRequest = request->pause();

    Serial.printf("[QUEUE][GET] Enqueueing path '%s' (queue depth before=%u).\n",
                  job->path, (unsigned)uxQueueMessagesWaiting(getQueue));

    if (xQueueSend(getQueue, &job, 0) != pdPASS)
    {
        Serial.println("[QUEUE][GET] ERROR: Queue full; returning HTTP 503.");

        if (auto pausedRequest = job->phoneRequest.lock())
        {
            pausedRequest->send(
                503,
                "application/json",
                "{\"message\":\"ESP32 GET queue is full.\"}"
            );
        }

        delete job;
        return;
    }

    Serial.printf("[QUEUE][GET] Request queued successfully (queue depth now=%u).\n",
                  (unsigned)uxQueueMessagesWaiting(getQueue));
}

// =====================================================
// QUEUE POST REQUEST
// =====================================================

void QueuePostRequest(AsyncWebServerRequest* request)
{
    // This is the async server callback context, not the POST worker task.
    const int callbackCore = xPortGetCoreID();

    Serial.println();
    Serial.printf("[RX][POST][callback core %d] Incoming request: %s\n",
                  callbackCore, request->url().c_str());

    // The body handler assembles incoming chunks in _tempObject before this
    // callback runs. Retrieve that completed buffer here.
    RequestBodyBuffer* bodyBuffer =
        static_cast<RequestBodyBuffer*>(request->_tempObject);

    if (request->_tempObject == BODY_ALLOCATION_FAILED)
    {
        request->_tempObject = nullptr;
        Serial.println("[RX][POST] ERROR: Request-body buffer allocation failed.");
        request->send(
            500,
            "application/json",
            "{\"message\":\"ESP32 could not allocate request body.\"}"
        );
        return;
    }

    if (bodyBuffer != nullptr)
    {
        request->_tempObject = nullptr;

        if (bodyBuffer->tooLarge)
        {
            delete bodyBuffer;
            Serial.printf("[RX][POST] Rejected: body exceeds %u-byte limit.\n",
                          (unsigned)MAX_BODY_SIZE);
            request->send(
                413,
                "application/json",
                "{\"message\":\"Request body exceeds ESP32's size limit.\"}"
            );
            return;
        }
    }

    RequestJob* job = new (std::nothrow) RequestJob();

    if (job == nullptr)
    {
        delete bodyBuffer;
        Serial.println("[QUEUE][POST] ERROR: Could not allocate request job.");
        request->send(
            503,
            "application/json",
            "{\"message\":\"ESP32 could not allocate POST request.\"}"
        );
        return;
    }

    job->isGet = false;
    CopyString(job->path, sizeof(job->path), request->url());

    if (bodyBuffer != nullptr)
    {
        // Copy the assembled body into the job before releasing the temporary buffer.
        CopyString(job->body, sizeof(job->body), String(bodyBuffer->data));
        delete bodyBuffer;
    }

    CopyString(job->authorization, sizeof(job->authorization), request->header("Authorization"));
    CopyString(job->contentType, sizeof(job->contentType), request->header("Content-Type"));
    CopyString(job->accept, sizeof(job->accept), request->header("Accept"));

    const size_t bodyLength = strlen(job->body);
    Serial.printf("[RX][POST] Path='%s' | body bytes=%u | Content-Type='%s'\n",
                  job->path, (unsigned)bodyLength,
                  strlen(job->contentType) ? job->contentType : "(not supplied)");
    Serial.println("[RX][POST] Payload contents omitted from log to avoid exposing student data/OTP.");

    // These endpoints require JSON bodies. Reject an empty body before queueing.
    if ((strcmp(job->path, "/register") == 0 ||
         strcmp(job->path, "/attendance") == 0) && bodyLength == 0)
    {
        Serial.println("[RX][POST] ERROR: Required request body is empty.");
        delete job;
        request->send(
            400,
            "application/json",
            "{\"message\":\"Request body is empty at ESP32.\"}"
        );
        return;
    }

    // Keep the original phone request alive until the worker relays the result.
    job->phoneRequest = request->pause();

    Serial.printf("[QUEUE][POST] Enqueueing path '%s' (queue depth before=%u).\n",
                  job->path, (unsigned)uxQueueMessagesWaiting(postQueue));

    if (xQueueSend(postQueue, &job, 0) != pdPASS)
    {
        Serial.println("[QUEUE][POST] ERROR: Queue full; returning HTTP 503.");

        if (auto pausedRequest = job->phoneRequest.lock())
        {
            pausedRequest->send(
                503,
                "application/json",
                "{\"message\":\"ESP32 POST queue is full.\"}"
            );
        }

        delete job;
        return;
    }

    Serial.printf("[QUEUE][POST] Request queued successfully (queue depth now=%u).\n",
                  (unsigned)uxQueueMessagesWaiting(postQueue));
}

// =====================================================
// GET WORKER TASK
// =====================================================

void GET_Task(void* parameter)
{
    RequestJob* job = nullptr;
    const int executingCore = xPortGetCoreID();

    Serial.printf("[TASK][GET] Worker started. Executing on Core %d (pinned to Core 0).\n",
                  executingCore);

    while (true)
    {
        // Block without busy-waiting until the callback places a job in getQueue.
        if (xQueueReceive(getQueue, &job, portMAX_DELAY) == pdPASS)
        {
            Serial.printf("\n[QUEUE][GET] Dequeued request. Core=%d | remaining queue depth=%u\n",
                          xPortGetCoreID(), (unsigned)uxQueueMessagesWaiting(getQueue));
            ForwardRequest(job);
            Serial.printf("[TASK][GET] Request processing finished on Core %d.\n",
                          xPortGetCoreID());
        }
    }
}

// =====================================================
// POST WORKER TASK
// =====================================================

void POST_Task(void* parameter)
{
    RequestJob* job = nullptr;
    const int executingCore = xPortGetCoreID();

    Serial.printf("[TASK][POST] Worker started. Executing on Core %d (pinned to Core 1).\n",
                  executingCore);

    while (true)
    {
        // Block until a POST job is available in postQueue.
        if (xQueueReceive(postQueue, &job, portMAX_DELAY) == pdPASS)
        {
            Serial.printf("\n[QUEUE][POST] Dequeued request. Core=%d | remaining queue depth=%u\n",
                          xPortGetCoreID(), (unsigned)uxQueueMessagesWaiting(postQueue));
            ForwardRequest(job);
            Serial.printf("[TASK][POST] Request processing finished on Core %d.\n",
                          xPortGetCoreID());
        }
    }
}

// =====================================================
// REQUEST FORWARDING
// =====================================================

void ForwardRequest(RequestJob* job)
{
    if (job == nullptr)
    {
        Serial.println("[WORKER] ERROR: Received a null request job.");
        return;
    }

    // This is the core actually executing the worker, not the async callback core.
    const int executingCore = xPortGetCoreID();
    const char* method = job->isGet ? "GET" : "POST";

    Serial.printf("\n[FORWARD][Core %d] ===== Begin %s %s =====\n",
                  executingCore, method, job->path);

    // The phone may disconnect while its request is waiting in a queue.
    if (job->phoneRequest.expired())
    {
        Serial.printf("[FORWARD][Core %d] Phone disconnected before forwarding; dropping job.\n",
                      executingCore);
        delete job;
        return;
    }

    String laptopURL = String(LAPTOP_BASE_URL) + String(job->path);
    const size_t bodyLength = strlen(job->body);

    Serial.printf("[FORWARD][Core %d] Destination laptop: %s\n",
                  executingCore, laptopURL.c_str());
    Serial.printf("[FORWARD][Core %d] Request metadata: body=%u bytes | Content-Type=%s | Authorization=%s\n",
                  executingCore,
                  (unsigned)bodyLength,
                  strlen(job->contentType) ? job->contentType : "(none)",
                  strlen(job->authorization) ? "present" : "absent");
    Serial.printf("[FORWARD][Core %d] Forwarding request to laptop backend...\n",
                  executingCore);

    // HTTPClient performs the ESP32-to-laptop HTTP exchange.
    HTTPClient http;
    http.setTimeout(10000);

    if (!http.begin(laptopURL))
    {
        Serial.printf("[HTTP][Core %d] ERROR: Could not initialize backend connection.\n",
                      executingCore);

        if (auto phoneRequest = job->phoneRequest.lock())
        {
            phoneRequest->send(
                502,
                "application/json",
                "{\"message\":\"ESP32 could not connect to the laptop.\"}"
            );
        }

        delete job;
        return;
    }

    // Preserve relevant headers from the phone's original request.
    if (strlen(job->authorization) > 0)
        http.addHeader("Authorization", job->authorization);

    if (strlen(job->contentType) > 0)
        http.addHeader("Content-Type", job->contentType);
    else if (!job->isGet)
        http.addHeader("Content-Type", "application/json");

    if (strlen(job->accept) > 0)
        http.addHeader("Accept", job->accept);

    const char* responseHeaderKeys[] = { "Content-Type" };
    http.collectHeaders(responseHeaderKeys, 1);

    // Send the same HTTP method received from the phone.
    int responseCode;
    if (job->isGet)
    {
        responseCode = http.sendRequest("GET");
    }
    else
    {
        responseCode = http.sendRequest("POST", String(job->body));
    }

    if (responseCode > 0)
    {
        String responseBody = http.getString();
        String responseContentType = http.header("Content-Type");

        if (responseContentType.length() == 0)
            responseContentType = "application/json";

        // Log response metadata, not its contents: responses may contain student data.
        Serial.printf("[HTTP][Core %d] Backend response: HTTP %d | %u bytes | Content-Type=%s\n",
                      executingCore,
                      responseCode,
                      (unsigned)responseBody.length(),
                      responseContentType.c_str());

        if (auto phoneRequest = job->phoneRequest.lock())
        {
            // Relay the backend's status, content type, and body to the phone.
            phoneRequest->send(responseCode, responseContentType, responseBody);
            Serial.printf("[RELAY][Core %d] Backend response relayed to phone (HTTP %d).\n",
                          executingCore, responseCode);
        }
        else
        {
            Serial.printf("[RELAY][Core %d] Phone disconnected; response could not be delivered.\n",
                          executingCore);
        }
    }
    else
    {
        Serial.printf("[HTTP][Core %d] Backend connection failed: %s\n",
                      executingCore, http.errorToString(responseCode).c_str());

        if (auto phoneRequest = job->phoneRequest.lock())
        {
            phoneRequest->send(
                502,
                "application/json",
                "{\"message\":\"ESP32 could not reach the laptop server.\"}"
            );
            Serial.printf("[RELAY][Core %d] Returned HTTP 502 to phone.\n", executingCore);
        }
    }

    http.end();
    Serial.printf("[FORWARD][Core %d] ===== Request forwarding complete =====\n",
                  executingCore);
    delete job;
}