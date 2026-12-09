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
    Serial.println("[SYS] GET worker -> Core 0 | POST worker -> Core 1.");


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
    Serial.println();
    Serial.println("[ESP32] GET request received.");

    // -------------------------------------------------
    // 1. Allocate request job.
    // -------------------------------------------------

    RequestJob* job = new (std::nothrow) RequestJob();

    if (job == nullptr)
    {
        request->send(
            503,
            "application/json",
            "{\"message\":\"ESP32 could not allocate GET request.\"}"
        );

        return;
    }


    job->isGet = true;

    CopyString(
        job->path,
        sizeof(job->path),
        request->url()
    );

    CopyString(
        job->authorization,
        sizeof(job->authorization),
        request->header("Authorization")
    );

    CopyString(
        job->contentType,
        sizeof(job->contentType),
        request->header("Content-Type")
    );

    CopyString(
        job->accept,
        sizeof(job->accept),
        request->header("Accept")
    );


    // -------------------------------------------------
    // 2. Pause original HTTP request.
    // -------------------------------------------------

    job->phoneRequest = request->pause();


    // -------------------------------------------------
    // 3. Add request to GET queue.
    // -------------------------------------------------

    Serial.println("[ESP32] Adding request to GET queue...");

    if (xQueueSend(getQueue, &job, 0) != pdPASS)
    {
        Serial.println("[ESP32] GET queue is full!");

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

    Serial.println("[ESP32] GET request queued.");
}


// =====================================================
// QUEUE POST REQUEST
// =====================================================

void QueuePostRequest(AsyncWebServerRequest* request)
{
    Serial.println();
    Serial.println("[ESP32] POST request received.");


    // -------------------------------------------------
    // 1. Retrieve reconstructed body.
    // -------------------------------------------------

    RequestBodyBuffer* bodyBuffer =
        static_cast<RequestBodyBuffer*>(request->_tempObject);


    if (request->_tempObject == BODY_ALLOCATION_FAILED)
    {
        request->_tempObject = nullptr;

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

            request->send(
                413,
                "application/json",
                "{\"message\":\"Request body exceeds ESP32's size limit.\"}"
            );

            return;
        }
    }


    // -------------------------------------------------
    // 2. Allocate request job.
    // -------------------------------------------------

    RequestJob* job = new (std::nothrow) RequestJob();

    if (job == nullptr)
    {
        delete bodyBuffer;

        request->send(
            503,
            "application/json",
            "{\"message\":\"ESP32 could not allocate POST request.\"}"
        );

        return;
    }


    job->isGet = false;

    CopyString(
        job->path,
        sizeof(job->path),
        request->url()
    );


    // -------------------------------------------------
    // 3. Copy body into request job.
    // -------------------------------------------------

    if (bodyBuffer != nullptr)
    {
        CopyString(
            job->body,
            sizeof(job->body),
            String(bodyBuffer->data)
        );

        delete bodyBuffer;
    }


    // -------------------------------------------------
    // 4. Copy original headers.
    // -------------------------------------------------

    CopyString(
        job->authorization,
        sizeof(job->authorization),
        request->header("Authorization")
    );

    CopyString(
        job->contentType,
        sizeof(job->contentType),
        request->header("Content-Type")
    );

    CopyString(
        job->accept,
        sizeof(job->accept),
        request->header("Accept")
    );


    // -------------------------------------------------
    // 5. Validate POST body.
    // -------------------------------------------------

    Serial.printf("[CORE %d] Path: ", executingCore);
    Serial.println(job->path);

    Serial.printf("[CORE %d] Body length: ", executingCore);
    Serial.println(strlen(job->body));

    if (
        (strcmp(job->path, "/register") == 0 ||
         strcmp(job->path, "/attendance") == 0) &&
        strlen(job->body) == 0
    )
    {
        Serial.println("[ESP32] ERROR: POST body is empty!");

        delete job;

        request->send(
            400,
            "application/json",
            "{\"message\":\"Request body is empty at ESP32.\"}"
        );

        return;
    }


    // -------------------------------------------------
    // 6. Pause original HTTP request.
    // -------------------------------------------------

    job->phoneRequest = request->pause();


    // -------------------------------------------------
    // 7. Add request to POST queue.
    // -------------------------------------------------

    Serial.println("[ESP32] Adding request to POST queue...");

    if (xQueueSend(postQueue, &job, 0) != pdPASS)
    {
        Serial.println("[ESP32] POST queue is full!");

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

    Serial.println("[ESP32] POST request queued.");
}


// =====================================================
// GET WORKER TASK
// =====================================================

void GET_Task(void* parameter)
{
    RequestJob* job = nullptr;

    Serial.printf("[GET] Worker started on Core %d.\n", xPortGetCoreID());

    while (true)
    {
        // Wait until a GET request enters the queue.

        if (
            xQueueReceive(
                getQueue,
                &job,
                portMAX_DELAY
            ) == pdPASS
        )
        {
            Serial.println();
            Serial.printf("========== GET TASK | CORE %d ==========\n", xPortGetCoreID());

            ForwardRequest(job);

            Serial.println("[ESP32] GET task completed.");
            Serial.println("==============================");
        }
    }
}


// =====================================================
// POST WORKER TASK
// =====================================================

void POST_Task(void* parameter)
{
    RequestJob* job = nullptr;

    Serial.printf("[POST] Worker started on Core %d.\n", xPortGetCoreID());

    while (true)
    {
        // Wait until a POST request enters the queue.

        if (
            xQueueReceive(
                postQueue,
                &job,
                portMAX_DELAY
            ) == pdPASS
        )
        {
            Serial.println();
            Serial.printf("========== POST TASK | CORE %d ==========\n", xPortGetCoreID());

            ForwardRequest(job);

            Serial.println("[ESP32] POST task completed.");
            Serial.println("===============================");
        }
    }
}


// =====================================================
// REQUEST FORWARDING
// =====================================================

void ForwardRequest(RequestJob* job)
{
    if (job == nullptr)
        return;

    const int executingCore = xPortGetCoreID();

    Serial.printf(
        "\n[CORE %d] ForwardRequest() is processing a job.\n",
        executingCore
    );


    // -------------------------------------------------
    // 1. Check whether phone request still exists.
    // -------------------------------------------------

    if (job->phoneRequest.expired())
    {
        Serial.println("[ESP32] Phone disconnected before processing.");

        delete job;

        return;
    }


    // -------------------------------------------------
    // 2. Identify HTTP method.
    // -------------------------------------------------

    const char* method =
        job->isGet ? "GET" : "POST";


    // -------------------------------------------------
    // 3. Construct destination URL.
    // -------------------------------------------------

    String requestPath = job->path;

    String laptopURL =
        String(LAPTOP_BASE_URL) + requestPath;


    Serial.printf("[CORE %d] Method: ", executingCore);
    Serial.println(method);

    Serial.printf("[CORE %d] Path: ", executingCore);
    Serial.println(requestPath);

    Serial.printf("[CORE %d] Destination: ", executingCore);
    Serial.println(laptopURL);


    // -------------------------------------------------
    // 4. Display request information.
    // -------------------------------------------------

    Serial.printf("[CORE %d] Incoming request body:\n", executingCore);

    if (strlen(job->body) > 0)
    {
        Serial.println(job->body);
    }
    else
    {
        Serial.println("[ESP32] No request body.");
    }

    Serial.printf("[CORE %d] Body length: ", executingCore);
    Serial.println(strlen(job->body));

    Serial.printf("[CORE %d] Content-Type: ", executingCore);
    Serial.println(job->contentType);

    Serial.printf("[CORE %d] Authorization header present: ", executingCore);
    Serial.println(
        strlen(job->authorization) > 0
            ? "YES"
            : "NO"
    );


    // -------------------------------------------------
    // 5. Prepare laptop HTTP request.
    // -------------------------------------------------

    HTTPClient http;

    http.setTimeout(10000);

    if (!http.begin(laptopURL))
    {
        Serial.println("[ESP32] Could not initialize HTTP.");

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


    // -------------------------------------------------
    // 6. Forward original headers.
    // -------------------------------------------------

    if (strlen(job->authorization) > 0)
    {
        http.addHeader(
            "Authorization",
            job->authorization
        );
    }

    if (strlen(job->contentType) > 0)
    {
        http.addHeader(
            "Content-Type",
            job->contentType
        );
    }
    else if (!job->isGet)
    {
        http.addHeader(
            "Content-Type",
            "application/json"
        );
    }

    if (strlen(job->accept) > 0)
    {
        http.addHeader(
            "Accept",
            job->accept
        );
    }


    // -------------------------------------------------
    // 7. Collect laptop response headers.
    // -------------------------------------------------

    const char* responseHeaderKeys[] = {
        "Content-Type"
    };

    http.collectHeaders(
        responseHeaderKeys,
        1
    );


    // -------------------------------------------------
    // 8. Forward request to laptop.
    // -------------------------------------------------

    Serial.printf("[CORE %d] Sending request to laptop...\n", executingCore);

    int responseCode;

    if (job->isGet)
    {
        responseCode = http.sendRequest("GET");
    }
    else
    {
        responseCode = http.sendRequest(
            "POST",
            String(job->body)
        );
    }


    Serial.printf("[CORE %d] Laptop response code: ", executingCore);
    Serial.println(responseCode);


    // -------------------------------------------------
    // 9. Relay laptop response to phone.
    // -------------------------------------------------

    if (responseCode > 0)
    {
        String responseBody = http.getString();

        String responseContentType =
            http.header("Content-Type");

        if (responseContentType.length() == 0)
        {
            responseContentType = "application/json";
        }

        Serial.printf("[CORE %d] Laptop response body:\n", executingCore);
        Serial.println(responseBody);

        Serial.printf("[CORE %d] Sending HTTP status to phone: ", executingCore);
        Serial.println(responseCode);


        if (auto phoneRequest = job->phoneRequest.lock())
        {
            phoneRequest->send(
                responseCode,
                responseContentType,
                responseBody
            );

            Serial.printf("[CORE %d] Response sent to phone.\n", executingCore);
        }
        else
        {
            Serial.printf("[CORE %d] Phone disconnected before response.\n", executingCore);
        }
    }
    else
    {
        Serial.printf("[CORE %d] Connection error: ", executingCore);
        Serial.println(http.errorToString(responseCode));

        if (auto phoneRequest = job->phoneRequest.lock())
        {
            phoneRequest->send(
                502,
                "application/json",
                "{\"message\":\"ESP32 could not reach the laptop server.\"}"
            );
        }
    }


    // -------------------------------------------------
    // 10. Release HTTP resources.
    // -------------------------------------------------

    http.end();

    delete job;

    Serial.printf("[CORE %d] Request forwarding complete.\n", executingCore);
}