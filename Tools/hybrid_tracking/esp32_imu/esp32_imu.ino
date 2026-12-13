// Neutral VR controller IMU telemetry. ESP32 + MPU6050, SDA=21, SCL=22.
#include <WiFi.h>
#include <WiFiUdp.h>
#include <Wire.h>
const char* WIFI_SSID="YOUR_WIFI";
const char* WIFI_PASS="YOUR_PASSWORD";
IPAddress phone(192,168,1,100); // EDIT to main iPhone private IP
WiFiUDP udp;
constexpr uint8_t MPU=0x68;
float bias[3]={0,0,0};
uint32_t seq=0, lastUs=0;

bool readGyro(float g[3]) {
  Wire.beginTransmission(MPU); Wire.write(0x43);
  if (Wire.endTransmission(false)!=0) return false;
  if (Wire.requestFrom(MPU,(uint8_t)6)!=6) return false;
  for(int i=0;i<3;i++){
    uint16_t hi=Wire.read(), lo=Wire.read();
    g[i]=(int16_t)((hi<<8)|lo)/65.5f; // 500 degrees/s range
  }
  return true;
}
void regWrite(uint8_t r,uint8_t v) {
  Wire.beginTransmission(MPU); Wire.write(r); Wire.write(v); Wire.endTransmission();
}
void setup(){
  Serial.begin(115200); Wire.begin(21,22); Wire.setClock(400000);
  regWrite(0x6B,0x01); regWrite(0x1B,0x08); regWrite(0x1A,0x03);
  delay(100);
  Serial.println("Keep IMU absolutely still for gyro zero.");
  int n=0;
  for(int i=0;i<500;i++){float g[3]; if(readGyro(g)){for(int j=0;j<3;j++)bias[j]+=g[j]; n++;} delay(4);}
  if(n<450){Serial.println("MPU6050 read failed"); while(true)delay(1000);}
  for(int j=0;j<3;j++)bias[j]/=n;
  WiFi.mode(WIFI_STA); WiFi.begin(WIFI_SSID,WIFI_PASS);
  while(WiFi.status()!=WL_CONNECTED){delay(250);}
  udp.begin(8767); lastUs=micros(); Serial.println(WiFi.localIP());
}
void loop(){
  uint32_t now=micros(); if(now-lastUs<10000)return;
  float dt=(now-lastUs)*1e-6f; lastUs=now;
  float g[3]; if(!readGyro(g)||dt>.05f||WiFi.status()!=WL_CONNECTED)return;
  for(int i=0;i<3;i++)g[i]-=bias[i];
  // Adjust signs/order to match the tag's local Unity axes after physical orientation test.
  float x=g[0], y=-g[1], z=g[2];
  char msg[160]; snprintf(msg,sizeof(msg),"{\"seq\":%lu,\"x\":%.4f,\"y\":%.4f,\"z\":%.4f,\"dt\":%.5f}",
    (unsigned long)seq++,x,y,z,dt);
  udp.beginPacket(phone,8766); udp.print(msg); udp.endPacket();
}
