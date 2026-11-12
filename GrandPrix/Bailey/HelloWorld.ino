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

AsyncWebServer baileyServer(80);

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

void ConnectToWife();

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
    Serial.println("       BAILEY STARTING");
    Serial.println("=================================");


    // -------------------------------------------------
    // 1. Connect to Wi-Fi.
    // -------------------------------------------------

    ConnectToWife();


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
        Serial.println("[BAILEY] ERROR: Queue creation failed!");
        return;
    }

    Serial.println("[BAILEY] GET queue created.");
    Serial.println("[BAILEY] POST queue created.");


    // -------------------------------------------------
    // 3. Create GET worker task.
    // -------------------------------------------------

    BaseType_t getTaskResult = xTaskCreate(
        GET_Task,
        "GET_Task",
        8192,
        nullptr,
        1,
        nullptr
    );


    // -------------------------------------------------
    // 4. Create POST worker task.
    // -------------------------------------------------

    BaseType_t postTaskResult = xTaskCreate(
        POST_Task,
        "POST_Task",
        8192,
        nullptr,
        1,
        nullptr
    );


    if (getTaskResult != pdPASS || postTaskResult != pdPASS)
    {
        Serial.println("[BAILEY] ERROR: Task creation failed!");
        return;
    }

    Serial.println("[BAILEY] GET task created.");
    Serial.println("[BAILEY] POST task created.");


    // -------------------------------------------------
    // 5. Register HTTP routes.
    // -------------------------------------------------

    // Student registration.
    baileyServer.on(
        "/register",
        HTTP_POST,
        QueuePostRequest,
        nullptr,
        HandleRequestBody
    );


    // Submit attendance.
    baileyServer.on(
        "/attendance",
        HTTP_POST,
        QueuePostRequest,
        nullptr,
        HandleRequestBody
    );


    // Check attendance.
    baileyServer.on(
        "/attendance",
        HTTP_GET,
        QueueGetRequest
    );


    // -------------------------------------------------
    // 6. Handle unknown routes.
    // -------------------------------------------------

    baileyServer.onNotFound(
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

    baileyServer.begin();

    Serial.println("[BAILEY] Async HTTP server started.");
    Serial.println("[BAILEY] Waiting for phone requests...");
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

void ConnectToWife()
{
    WiFi.mode(WIFI_STA);

    WiFi.begin(
        WIFI_SSID,
        WIFI_PASSWORD
    );

    Serial.print("[BAILEY] Connecting to Wi-Fi");

    while (WiFi.status() != WL_CONNECTED)
    {
        delay(500);
        Serial.print(".");
    }

    Serial.println();

    Serial.print("[BAILEY] Bailey's IP: ");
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
                "[BAILEY] ERROR: Body allocation failed!"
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
    Serial.println("[BAILEY] GET request received.");

    // -------------------------------------------------
    // 1. Allocate request job.
    // -------------------------------------------------

    RequestJob* job = new (std::nothrow) RequestJob();

    if (job == nullptr)
    {
        request->send(
            503,
            "application/json",
            "{\"message\":\"Bailey could not allocate GET request.\"}"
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

    Serial.println("[BAILEY] Adding request to GET queue...");

    if (xQueueSend(getQueue, &job, 0) != pdPASS)
    {
        Serial.println("[BAILEY] GET queue is full!");

        if (auto pausedRequest = job->phoneRequest.lock())
        {
            pausedRequest->send(
                503,
                "application/json",
                "{\"message\":\"Bailey GET queue is full.\"}"
            );
        }

        delete job;

        return;
    }

    Serial.println("[BAILEY] GET request queued.");
}


// =====================================================
// QUEUE POST REQUEST
// =====================================================

void QueuePostRequest(AsyncWebServerRequest* request)
{
    Serial.println();
    Serial.println("[BAILEY] POST request received.");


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
            "{\"message\":\"Bailey could not allocate request body.\"}"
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
                "{\"message\":\"Request body exceeds Bailey's size limit.\"}"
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
            "{\"message\":\"Bailey could not allocate POST request.\"}"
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

    Serial.print("[BAILEY] Path: ");
    Serial.println(job->path);

    Serial.print("[BAILEY] Body length: ");
    Serial.println(strlen(job->body));

    if (
        (strcmp(job->path, "/register") == 0 ||
         strcmp(job->path, "/attendance") == 0) &&
        strlen(job->body) == 0
    )
    {
        Serial.println("[BAILEY] ERROR: POST body is empty!");

        delete job;

        request->send(
            400,
            "application/json",
            "{\"message\":\"Request body is empty at Bailey.\"}"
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

    Serial.println("[BAILEY] Adding request to POST queue...");

    if (xQueueSend(postQueue, &job, 0) != pdPASS)
    {
        Serial.println("[BAILEY] POST queue is full!");

        if (auto pausedRequest = job->phoneRequest.lock())
        {
            pausedRequest->send(
                503,
                "application/json",
                "{\"message\":\"Bailey POST queue is full.\"}"
            );
        }

        delete job;

        return;
    }

    Serial.println("[BAILEY] POST request queued.");
}


// =====================================================
// GET WORKER TASK
// =====================================================

void GET_Task(void* parameter)
{
    RequestJob* job = nullptr;

    Serial.println("[BAILEY] GET worker running.");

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
            Serial.println("========== GET TASK ==========");

            ForwardRequest(job);

            Serial.println("[BAILEY] GET task completed.");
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

    Serial.println("[BAILEY] POST worker running.");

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
            Serial.println("========== POST TASK ==========");

            ForwardRequest(job);

            Serial.println("[BAILEY] POST task completed.");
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


    // -------------------------------------------------
    // 1. Check whether phone request still exists.
    // -------------------------------------------------

    if (job->phoneRequest.expired())
    {
        Serial.println("[BAILEY] Phone disconnected before processing.");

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


    Serial.print("[BAILEY] Method: ");
    Serial.println(method);

    Serial.print("[BAILEY] Path: ");
    Serial.println(requestPath);

    Serial.print("[BAILEY] Destination: ");
    Serial.println(laptopURL);


    // -------------------------------------------------
    // 4. Display request information.
    // -------------------------------------------------

    Serial.println("[BAILEY] Incoming request body:");

    if (strlen(job->body) > 0)
    {
        Serial.println(job->body);
    }
    else
    {
        Serial.println("[BAILEY] No request body.");
    }

    Serial.print("[BAILEY] Body length: ");
    Serial.println(strlen(job->body));

    Serial.print("[BAILEY] Content-Type: ");
    Serial.println(job->contentType);

    Serial.print("[BAILEY] Authorization received: ");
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
        Serial.println("[BAILEY] Could not initialize HTTP.");

        if (auto phoneRequest = job->phoneRequest.lock())
        {
            phoneRequest->send(
                502,
                "application/json",
                "{\"message\":\"Bailey could not connect to the laptop.\"}"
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

    Serial.println("[BAILEY] Sending request to laptop...");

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


    Serial.print("[BAILEY] Laptop response code: ");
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

        Serial.println("[BAILEY] Laptop response body:");
        Serial.println(responseBody);

        Serial.print("[BAILEY] Sending HTTP status to phone: ");
        Serial.println(responseCode);


        if (auto phoneRequest = job->phoneRequest.lock())
        {
            phoneRequest->send(
                responseCode,
                responseContentType,
                responseBody
            );

            Serial.println("[BAILEY] Response sent to phone.");
        }
        else
        {
            Serial.println("[BAILEY] Phone disconnected before response.");
        }
    }
    else
    {
        Serial.print("[BAILEY] Connection error: ");
        Serial.println(http.errorToString(responseCode));

        if (auto phoneRequest = job->phoneRequest.lock())
        {
            phoneRequest->send(
                502,
                "application/json",
                "{\"message\":\"Bailey could not reach the laptop server.\"}"
            );
        }
    }


    // -------------------------------------------------
    // 10. Release HTTP resources.
    // -------------------------------------------------

    http.end();

    delete job;

    Serial.println("[BAILEY] Request forwarding complete.");
}