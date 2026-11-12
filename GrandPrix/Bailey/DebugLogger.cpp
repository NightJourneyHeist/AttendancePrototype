#include "DebugLogger.h"
// here is where debug stuff will when live testing (Implementation)

// const char* message = read the ORIGINAL message, DO NOT modify it 

// Normal information display
void DebugLogger::Info(const char* message)
{
    Serial.print("[INFO]");
    Serial.println(message);
}
// Still works but limts are being tested
void DebugLogger::Warning(const char* message)
{
    Serial.print("[WARNING]");
    Serial.println(message);
}

// Yup, you done goofed
void DebugLogger::Error(const char* message)
{
    Serial.print("[ERROR]");
    Serial.println(message);
}


// start writing into the a temp file 
void DebugLogger::Begin()
{
  // abort if mounting failed
  if(!LittleFS.begin())
  {
    DebugLogger::Error("Failed to mount filesystem");
    return;
  }
  // THIS WILL OVERWRITE THE DATA, USE (FILE_APPENED) FOR DATA PERSISTANCE
  File file = LittleFS.open("/debug.txt", FILE_WRITE);

  // abort if the file doesn't exist
  if(!file)
  {
    DebugLogger::Error("failed to open file");
    return;
  }

  // this is test data, replace it with actual transmitted data
  String testInput = "mmm testy :p";
  file.printf("The current message is: %s", testInput.c_str());
  file.close();

}

// clear debug.txt (in Bailey's file system) to start over
void DebugLogger::Clear_Logs()
{
  File file = LittleFS.open("/debug.txt", FILE_WRITE);
  file.close();
}

// get the current logs to send it over to laptop
void DebugLogger::Get_Logs()
{
  // open the file in reading mode to send it over
  File file = LittleFS.open("/debug.txt", FILE_READ);

  if(!file)
  {
    DebugLogger::Error("Failed to get logs");
    return;
  }

  // LOG_START and \NLOG_END are markers that can be used to know when to write stuff
  Serial.println("LOG_START");

  // read the file and write it into the usb cable
  while(file.available())
  {
    Serial.write(file.read());
  }
  Serial.println("\nLOG_END");
  file.close();
}

// is the device alive or. . ?
void DebugLogger::Get_Status()
{

}