// here is where debug stuff will when live testing (Libarary)

#pragma once

#include <Arduino.h>
#include <LittleFS.h>

class DebugLogger
{
    public:
      static void Info(const char* message);
      static void Warning(const char* message);
      static void Error(const char* message);
      static void Begin();
      static void Get_Logs();
      static void Clear_Logs();
      static void Get_Status();
};

