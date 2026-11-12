# Grand Prix
### Local Wi-Fi Based Student Attendance System

Grand Prix is a university attendance system designed to record and verify student attendance using a local Wi-Fi network.

Students use an Android application to register and submit attendance. An ESP32-C3 board named **Bailey** acts as an HTTP relay between the mobile application and the laptop hosting the server. The server validates requests and stores attendance information in SQLite databases.

The system is designed to operate over a local network without requiring an internet connection for its core attendance functionality.

> **Project status:** The current prototype supports one class and implements student registration, authentication, attendance submission, attendance checking, and lecturer administration.

---

## Table of Contents

1. [System Architecture](#1-system-architecture)
2. [Repository Structure](#2-repository-structure)
3. [Requirements and Dependencies](#3-requirements-and-dependencies)
4. [Network Configuration](#4-network-configuration)
5. [Getting Started](#5-getting-started-running-the-complete-system)
6. [Building and Installing the Android Application](#6-building-and-installing-the-android-application)
7. [Using Grand Prix](#7-using-grand-prix)
8. [Programming Bailey](#8-programming-bailey)
9. [API Documentation](#9-api-documentation)
10. [Lecturer Administration](#10-lecturer-administration)
11. [Database Design](#11-database-design)
12. [Security Considerations](#12-security-considerations)
13. [Testing the API](#13-testing-the-api)
14. [Development Notes](#14-development-notes)
15. [License and Disclaimer](#license-and-disclaimer)

---

## 1. System Architecture

The system consists of four main components:

```text
              ANDROID PHONE
             (Avalonia / C#)
                    |
                    | HTTP Requests
                    v
               WI-FI ROUTER
                    |
                    v
             BAILEY (ESP32-C3)
            HTTP Relay + FreeRTOS
                    |
                    | Forwarded Requests
                    v
              LAPTOP SERVER
             ASP.NET Core / C#
                    |
                    v
               SQLite DATABASES
              /               \
          Master.db        Attendance.db
```

### Component responsibilities

| Component | Technology | Responsibility |
|---|---|---|
| Mobile application | C#, Avalonia UI | Student registration, attendance submission, and attendance checking |
| Bailey | ESP32-C3, Arduino C++ | Receives and forwards HTTP requests using separate GET and POST tasks |
| Backend server | .NET 10, ASP.NET Core | Authentication, activation, OTP validation, and attendance processing |
| Database | SQLite | Stores student information, activation data, authentication tokens, and attendance records |
| Lecturer dashboard | ASP.NET Core | OTP generation and student database management |

### Request flow

1. The student performs an action in the mobile application.
2. The application sends an HTTP request to Bailey.
3. Bailey forwards the request to the laptop server.
4. The server processes the request and interacts with the appropriate database.
5. The server returns a response through Bailey.
6. The mobile application displays the result.

Bailey acts as a relay. It does not make attendance or authentication decisions.

---

## 2. Repository Structure

The repository contains the following main components:

```text
GrandPrix/
│
├── GrandPrix.Android/
│   ├── Services/
│   ├── ViewModels/
│   └── Views/
│
├── GrandPrix.Server/
│   ├── Admin/
│   ├── Program.cs
│   ├── DatabaseManager.cs
│   ├── AdminDashboard.cs
│   └── AdminDatabaseDashboard.cs
│
└── Arduino/
    └── HelloWorld/
        ├── HelloWorld.ino
        ├── DebugLogger.h
        └── DebugLogger.cpp
```

- **GrandPrix.Android:** Android application source code.
- **GrandPrix.Server:** Backend API and lecturer administration functionality.
- **Arduino/HelloWorld:** Bailey's ESP32-C3 firmware.

---

## 3. Requirements and Dependencies

### Hardware

- Android smartphone.
- Beetle ESP32-C3 development board.
- Laptop or computer capable of running the backend server.
- Wi-Fi router.
- USB cable for programming the ESP32-C3.

All components must be connected to the same local network for the current implementation.

### Software

| Software | Version / Requirement |
|---|---|
| Operating system | Linux or Windows |
| .NET SDK | .NET 10 |
| Java JDK | Java 21 |
| Android SDK | Required for Android builds |
| Arduino IDE | Compatible with ESP32 board support |
| ESP32 board package | Espressif ESP32 |
| ADB | Android Debug Bridge |
| Git | Repository management |

### Backend dependencies

The server uses:

- ASP.NET Core
- Microsoft.Data.Sqlite

NuGet dependencies are managed through the server's `.csproj` file.

### Mobile application dependencies

The Android application uses:

- Avalonia UI
- CommunityToolkit.Mvvm
- .NET Android workload

Install the Android workload if it is not already available:

```bash
~/dotnet10/dotnet workload install android
```

Restore project dependencies:

```bash
~/dotnet10/dotnet restore
```

### Bailey dependencies

Install the following libraries through Arduino IDE's Library Manager:

- ESPAsyncWebServer
- AsyncTCP

The ESP32 Arduino board package also provides the FreeRTOS functionality used by Bailey. A separate FreeRTOS installation is not required.

For the Beetle ESP32-C3:

1. Open Arduino IDE.
2. Navigate to **File → Preferences**.
3. Add Espressif's ESP32 board package URL to Additional Boards Manager URLs.
4. Open **Tools → Board → Boards Manager**.
5. Search for `esp32`.
6. Install the package published by Espressif Systems.
7. Select an appropriate ESP32-C3 board configuration for the Beetle.

The exact board selection and upload settings may depend on the installed board package version.

---

## 4. Network Configuration

The current implementation uses the following local network configuration:

| Device | IP Address | Port |
|---|---|---|
| Bailey (ESP32-C3) | `192.168.1.100` | `80` |
| Laptop server | `192.168.1.101` | `5134` |

These addresses are examples from the development setup. They may need to be changed to match the network being used.

### Configuration locations

**Mobile application**

The API client sends requests to Bailey:

```text
http://192.168.1.100/
```

Check:

```text
GrandPrix.Android/Services/AttendanceApiClient.cs
```

**Bailey**

Bailey forwards requests to the laptop server:

```text
http://192.168.1.101:5134
```

Check the `LAPTOP_URL` configuration in:

```text
Arduino/HelloWorld/HelloWorld.ino
```

**Backend server**

The server must listen on an address accessible to other devices on the local network.

The current server configuration uses:

```text
http://0.0.0.0:5134
```

Make sure the laptop's firewall allows incoming connections on port `5134`.

> **Important:** If the router assigns different IP addresses through DHCP, update the configuration accordingly. Static DHCP leases are recommended to prevent device addresses from changing unexpectedly.

---

## 5. Getting Started: Running the Complete System

This section describes how to run the project using the development setup.

The instructions use the custom .NET installation located at `~/dotnet10/`. If your .NET SDK is installed elsewhere, replace that path with your own.

### Step 1: Clone the repository

```bash
git clone https://github.com/NightJourneyHeist/AttendancePrototype.git
cd AttendancePrototype/GrandPrix
```

### Step 2: Configure the network

Before starting the system, make sure the following addresses match your local network:

- Mobile application → Bailey's IP address.
- Bailey → Laptop server IP address and port.
- Laptop server → Listen on port `5134`.

See [Network Configuration](#4-network-configuration) for the relevant source files.

Make sure the laptop, phone, and Bailey are connected to the same Wi-Fi network.

### Step 3: Start the backend server

Open a terminal in the `GrandPrix` directory.

Run:

```bash
~/dotnet10/dotnet run --project GrandPrix.Server
```

The server should start and listen on port `5134`.

Keep this terminal running while testing the system.

The server manages the SQLite databases and handles registration, authentication, OTP validation, and attendance operations.

### Step 4: Program Bailey

Open:

```text
Arduino/HelloWorld/HelloWorld.ino
```

Before uploading:

1. Install the ESP32 board package.
2. Install ESPAsyncWebServer and AsyncTCP.
3. Configure the Wi-Fi credentials.
4. Verify that `LAPTOP_URL` points to the laptop server.
5. Select the Beetle ESP32-C3 board configuration.
6. Select the correct serial port.
7. Upload the sketch.

Once powered on, Bailey should connect to Wi-Fi and start its HTTP server.

Check the Arduino Serial Monitor to verify that Bailey connects successfully and displays its IP address.

### Step 5: Build the Android application

Open another terminal in the `GrandPrix` directory.

Build the Android application using:

```bash
~/dotnet10/dotnet build GrandPrix.Android/GrandPrix.Android.csproj \
-p:AndroidSdkDirectory="$ANDROID_HOME" \
-p:EmbedAssembliesIntoApk=true
```

The `EmbedAssembliesIntoApk` property ensures that the managed application assemblies are bundled into the generated APK.

This is the build configuration used for the development version of Grand Prix.

### Step 6: Install the application

Connect an Android phone through USB and enable USB debugging.

Check that ADB detects the device:

```bash
adb devices
```

Install or update the application:

```bash
adb install -r GrandPrix.Android/bin/Debug/net10.0-android/com.CompanyName.GrandPrix-Signed.apk
```

The `-r` option reinstalls the application while preserving its existing application data where possible.

Once installed, launch Grand Prix on the phone.

---

## 6. Building and Installing the Android Application

For convenience, the complete build and installation commands are shown below.

### Build APK

```bash
~/dotnet10/dotnet build GrandPrix.Android/GrandPrix.Android.csproj \
-p:AndroidSdkDirectory="$ANDROID_HOME" \
-p:EmbedAssembliesIntoApk=true
```

### Install APK

```bash
adb install -r GrandPrix.Android/bin/Debug/net10.0-android/com.CompanyName.GrandPrix-Signed.apk
```

### Troubleshooting

**ADB cannot find the device**

Check that:

- USB debugging is enabled.
- The phone has authorized the connected computer.
- The USB cable supports data transfer.

Then run:

```bash
adb devices
```

**Android SDK path cannot be found**

Check the environment variable:

```bash
echo $ANDROID_HOME
```

If it is empty, configure it to point to your installed Android SDK directory before building.

**APK cannot be found**

Make sure the build completed successfully and check the output directory:

```text
GrandPrix.Android/bin/Debug/net10.0-android/
```

---

## 7. Using Grand Prix

Once the server, Bailey, and Android application are running, the system can be tested through a complete student attendance session.

### 7.1 Prepare the student roster

The lecturer must first import the student roster through the database administration dashboard.

The CSV file should contain:

```csv
StudentID,Name,Email
1001,Student One,student1@university.edu
1002,Student Two,student2@university.edu
```

The roster is used to verify student information during registration.

Importing an existing roster should not create duplicate student entries.

### 7.2 Activate a student account

1. The lecturer issues an activation code for a student.
2. The student receives the code in person.
3. The student opens the registration page in the Android application.
4. The student enters their name, email, and activation code.
5. The application sends the registration request through Bailey.
6. The server validates the information and activates the account.
7. The server returns an authentication token to the application.

Activation codes contain nine digits and remain valid for fifteen minutes.

Each activation code is intended for one-time use.

### 7.3 Generate a classroom OTP

1. The lecturer opens the OTP administration dashboard.
2. The lecturer generates a new classroom OTP.
3. The lecturer provides the OTP to the class.

The classroom OTP contains six digits and remains valid for five minutes.

Generating a new OTP replaces the previous one.

### 7.4 Submit attendance

1. The student opens the attendance page.
2. The student enters the classroom OTP.
3. The application sends an authenticated POST request.
4. Bailey forwards the request to the backend.
5. The server validates the student's token and the OTP.
6. The server checks whether attendance has already been recorded.
7. If valid, the attendance record is saved.

The application displays the server's response.

### 7.5 Check attendance

The student can use the attendance checking functionality in the application to retrieve their current attendance status.

The server checks the authenticated student's record and returns whether attendance has been submitted.

### Complete usage flow

```text
LECTURER
   |
   +---- Imports Student Roster
   |
   +---- Issues Activation Code
   |
   +---- Generates Classroom OTP
                 |
                 v
              STUDENT
                 |
          Registers Account
                 |
          Receives Token
                 |
          Enters Classroom OTP
                 |
          Submits Attendance
                 |
                 v
          BACKEND VALIDATION
                 |
          Checks Token and OTP
                 |
          Checks Duplicate Record
                 |
          Saves Attendance
                 |
                 v
          STUDENT CONFIRMATION
```

---

## 8. Programming Bailey

Bailey uses the ESP32-C3 and Arduino C++.

The firmware is located at:

```text
Arduino/HelloWorld/HelloWorld.ino
```

### Task scheduling

Bailey uses FreeRTOS tasks and queues to separate incoming GET and POST requests.

```text
             INCOMING REQUESTS
                     |
              Request Handler
                     |
             +-------+-------+
             |               |
            GET             POST
             |               |
          GET Queue       POST Queue
             |               |
          GET Task        POST Task
             |               |
             +-------+-------+
                     |
               LAPTOP SERVER
```

The current implementation uses separate worker tasks and queues for the two request types. Each queue has a capacity of four waiting jobs.

The ESP32-C3 is a single-core microcontroller. Therefore, these tasks are independently scheduled by FreeRTOS and share CPU time rather than executing on separate processor cores.

Bailey forwards the original HTTP request information to the laptop server and returns the server's response to the phone.

It does not independently validate student credentials or attendance.

---

## 9. API Documentation

The backend exposes HTTP endpoints for student registration and attendance operations.

Mobile application requests are sent to Bailey, which forwards them to the laptop server.

### Base addresses

**Mobile application → Bailey**

```text
http://192.168.1.100
```

**Bailey → Backend server**

```text
http://192.168.1.101:5134
```

The endpoint paths and request formats below describe the backend API.

### 9.1 Student Registration

**Endpoint**

```http
POST /register
```

**Purpose**

Registers a student using their personal information and an activation code issued by the lecturer.

**Request body**

```json
{
  "studentName": "Student One",
  "studentEmail": "student1@university.edu",
  "activationCode": "123456789"
}
```

**Authentication:** Not required.

**Process**

1. The server checks the supplied student information against the imported roster.
2. The server validates the activation code.
3. The activation code must be valid and not expired.
4. If validation succeeds, the student's account is activated.
5. The server generates an authentication token and returns it to the application.

**Successful response**

```json
{
  "message": "Registration successful",
  "studentId": 1001,
  "token": "<authentication-token>"
}
```

The returned token must be stored securely by the mobile application. It is required for subsequent authenticated requests.

---

### 9.2 Submit Attendance

**Endpoint**

```http
POST /attendance
```

**Purpose**

Submits a student's attendance using their authentication token and the current classroom OTP.

**Request headers**

```http
Authorization: Bearer <authentication-token>
Content-Type: application/json
```

**Request body**

```json
{
  "otp": "123456"
}
```

**Authentication:** Required.

**Process**

1. The server validates the student's authentication token.
2. The server checks the submitted OTP.
3. The OTP must be valid and not expired.
4. The server checks whether the student has already submitted attendance.
5. If all checks succeed, the attendance record is stored in `Attendance.db`.

The server prevents duplicate attendance submissions.

---

### 9.3 Check Attendance

**Endpoint**

```http
GET /attendance
```

**Purpose**

Checks whether the authenticated student has submitted attendance.

**Request headers**

```http
Authorization: Bearer <authentication-token>
```

**Authentication:** Required.

**Successful response**

```json
{
  "signedIn": true
}
```

If the student has not submitted attendance:

```json
{
  "signedIn": false
}
```

No query parameters or request body are required.

---

## 10. Lecturer Administration

The lecturer has access to administrative functionality through the server's dashboards.

The current implementation includes:

| Functionality | Description |
|---|---|
| OTP generation | Generates a six-digit classroom OTP |
| OTP expiration | Classroom OTP remains valid for five minutes |
| Student database | Displays registered student information |
| CSV import | Imports the student roster |
| Individual reset | Resets a selected student's activation or attendance state |
| Attendance reset | Clears attendance records |
| Full reset | Resets the relevant student and attendance data |

The dashboard route definitions can be found in:

- `GrandPrix.Server/AdminDashboard.cs`
- `GrandPrix.Server/AdminDatabaseDashboard.cs`

### Activation codes and classroom OTPs

These are two separate mechanisms:

| Feature | Activation code | Classroom OTP |
|---|---|---|
| Purpose | Student registration | Attendance verification |
| Issued by | Lecturer | Lecturer |
| Length | 9 digits | 6 digits |
| Validity | 15 minutes | 5 minutes |
| Usage | One-time activation | Attendance submission |
| Storage | Hashed | Hashed |

A student must first activate their account before submitting attendance.

---

## 11. Database Design

Grand Prix uses two SQLite databases to separate student management from attendance records.

### Master.db

Stores information related to students and authentication.

It includes:

- Student records.
- Student activation state.
- Activation code hashes and expiration information.
- Authentication token hashes.
- Registration timestamps.
- Current classroom OTP information.

### Attendance.db

Stores attendance records.

The `AttendanceList` table contains:

| Column | Description |
|---|---|
| StudentID | Identifies the student |
| Attended | Indicates whether attendance was recorded |
| RecordedAtUtc | UTC timestamp of the attendance record |

The student ID connects attendance records to student information in `Master.db`.

### Data separation

```text
              Master.db
          +------------------+
          | Students         |
          | Activation Data  |
          | Token Data       |
          | Classroom OTP    |
          +------------------+
                   |
                   | StudentID
                   |
          +------------------+
          | AttendanceList   |
          |                  |
          | StudentID        |
          | Attended         |
          | RecordedAtUtc    |
          +------------------+
              Attendance.db
```

---

## 12. Security Considerations

The current project is a local-network prototype.

Implemented security mechanisms include:

- Lecturer-issued activation codes.
- Time-limited activation codes.
- Hashed activation code storage.
- Random authentication tokens.
- Hashed authentication token storage.
- Bearer-token authentication.
- Time-limited classroom OTPs.
- Hashed OTP storage.
- Duplicate attendance prevention.

### Current limitations

The current implementation uses HTTP rather than HTTPS.

It is intended for controlled local-network testing, not deployment over an untrusted public network.

Before production deployment, additional security measures should be considered, including:

- HTTPS and certificate management.
- Stronger administrative authentication and authorization.
- Secure storage of authentication tokens on Android.
- Protection against network-level interception.
- Rate limiting and request abuse protection.
- Secure handling of database backups.

---

## 13. Testing the API

The backend can be tested independently using `curl`.

These examples target the laptop server directly. To test the complete system, send the same requests through Bailey's IP address instead.

### Check server availability

```bash
curl http://localhost:5134
```

This is a basic connectivity check. A response from the root path is not guaranteed unless a root endpoint is configured.

### Register a student

```bash
curl -X POST http://localhost:5134/register \
  -H "Content-Type: application/json" \
  -d '{
    "studentName": "Student One",
    "studentEmail": "student1@university.edu",
    "activationCode": "123456789"
  }'
```

### Submit attendance

Replace the token and OTP with valid values:

```bash
curl -X POST http://localhost:5134/attendance \
  -H "Authorization: Bearer YOUR_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{
    "otp": "123456"
  }'
```

### Check attendance

```bash
curl http://localhost:5134/attendance \
  -H "Authorization: Bearer YOUR_TOKEN"
```

---

## 14. Development Notes

A few important points for contributors:

1. Keep the phone's API address pointed at Bailey, not directly at the laptop.
2. Bailey should remain a request relay. Authentication and attendance decisions belong to the backend.
3. Keep the GET and POST request paths separate when modifying Bailey's scheduling logic.
4. Avoid storing plaintext activation codes, authentication tokens, or OTPs in the databases.
5. Test database changes carefully, especially when modifying student activation or attendance reset functionality.
6. Update the network configuration whenever the local IP addresses change.

For detailed implementation and source-code exploration, start with the following files:

| File | Main responsibility |
|---|---|
| `GrandPrix.Android/Services/AttendanceApiClient.cs` | Mobile HTTP communication |
| `GrandPrix.Server/Program.cs` | Backend API endpoints |
| `GrandPrix.Server/DatabaseManager.cs` | Database operations |
| `GrandPrix.Server/AdminDashboard.cs` | Lecturer OTP dashboard |
| `GrandPrix.Server/AdminDatabaseDashboard.cs` | Student database administration |
| `Arduino/HelloWorld/HelloWorld.ino` | Bailey HTTP relay and task scheduling |

---

## License and Disclaimer

No license has been selected for this repository yet.

This is a university prototype developed for educational and experimental purposes. It was built under time constraints, and parts of the implementation were developed with AI assistance.

Use and modify the project at your own risk. Review the code and security considerations before deploying it in a real attendance environment.

: D
