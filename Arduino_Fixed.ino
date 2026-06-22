#define TRIG_PIN 9
#define ECHO_PIN 10
#define RED_LED 2
#define YELLOW_LED 3
#define GREEN_LED 4
#define BUZZER 6

bool BUZZER_ENABLED = true;
bool systemEnabled = false;

// Laikmačiai (millis() metodas)
unsigned long lastMeasurement = 0;
unsigned long lastBuzzerToggle = 0;
unsigned long lastLedToggle = 0;

const unsigned long MEASUREMENT_INTERVAL = 100; // Matavimas kas 100ms
int buzzerInterval = 0;
int ledInterval = 0;
bool buzzerState = false;
bool ledState = false;
int currentTone = 0;

// ---- Matuojame atstumą ----
float getDistance() {
  digitalWrite(TRIG_PIN, LOW);
  delayMicroseconds(2);
  digitalWrite(TRIG_PIN, HIGH);
  delayMicroseconds(10);
  digitalWrite(TRIG_PIN, LOW);
  
  long duration = pulseIn(ECHO_PIN, HIGH, 30000);
  if (duration == 0) return -1;
  return duration * 0.0343 / 2.0;
}

void setup() {
  Serial.begin(9600);
  pinMode(TRIG_PIN, OUTPUT);
  pinMode(ECHO_PIN, INPUT);
  pinMode(RED_LED, OUTPUT);
  pinMode(YELLOW_LED, OUTPUT);
  pinMode(GREEN_LED, OUTPUT);
  pinMode(BUZZER, OUTPUT);
  
  Serial.println("READY");
}

// ---- LED + BUZZER logika BE DELAY ----
void updateParkingLogic(float distance_cm) {
  // Nustatome intervalus pagal atstumą
  if (distance_cm > 50) {
    // Žalia zona
    digitalWrite(GREEN_LED, HIGH);
    digitalWrite(YELLOW_LED, LOW);
    digitalWrite(RED_LED, LOW);
    noTone(BUZZER);
    buzzerInterval = 0;
    ledInterval = 0;
  }
  else if (distance_cm > 30) {
    // Geltona zona
    digitalWrite(GREEN_LED, LOW);
    digitalWrite(YELLOW_LED, HIGH);
    digitalWrite(RED_LED, LOW);
    noTone(BUZZER);
    buzzerInterval = 0;
    ledInterval = 0;
  }
  else if (distance_cm > 25) {
    // Raudona zona - lėtas pypimas
    digitalWrite(GREEN_LED, LOW);
    digitalWrite(YELLOW_LED, LOW);
    buzzerInterval = 500;
    currentTone = 1000;
    ledInterval = 0;
    digitalWrite(RED_LED, HIGH);
  }
  else if (distance_cm > 20) {
    // Raudona zona - vidutinis pypimas + mirksėjimas
    digitalWrite(GREEN_LED, LOW);
    digitalWrite(YELLOW_LED, LOW);
    buzzerInterval = 150;
    currentTone = 1500;
    ledInterval = 150;
  }
  else if (distance_cm > 15) {
    // Raudona zona - greitas pypimas + mirksėjimas
    digitalWrite(GREEN_LED, LOW);
    digitalWrite(YELLOW_LED, LOW);
    buzzerInterval = 100;
    currentTone = 2000;
    ledInterval = 100;
  }
  else if (distance_cm > 10) {
    // Raudona zona - labai greitas pypimas + mirksėjimas
    digitalWrite(GREEN_LED, LOW);
    digitalWrite(YELLOW_LED, LOW);
    buzzerInterval = 50;
    currentTone = 2500;
    ledInterval = 50;
  }
  else if (distance_cm > 0) {
    // Kritinė zona - nuolatinis pypimas
    digitalWrite(GREEN_LED, LOW);
    digitalWrite(YELLOW_LED, LOW);
    digitalWrite(RED_LED, HIGH);
    if (BUZZER_ENABLED) tone(BUZZER, 3500);
    buzzerInterval = 0;
    ledInterval = 0;
  }
}

// ---- Buzzer valdymas be delay ----
void handleBuzzer() {
  if (!BUZZER_ENABLED || buzzerInterval == 0) return;
  
  unsigned long currentTime = millis();
  if (currentTime - lastBuzzerToggle >= buzzerInterval) {
    lastBuzzerToggle = currentTime;
    buzzerState = !buzzerState;
    
    if (buzzerState) {
      tone(BUZZER, currentTone);
    } else {
      noTone(BUZZER);
    }
  }
}

// ---- LED mirksėjimas be delay ----
void handleLED() {
  if (ledInterval == 0) return;
  
  unsigned long currentTime = millis();
  if (currentTime - lastLedToggle >= ledInterval) {
    lastLedToggle = currentTime;
    ledState = !ledState;
    digitalWrite(RED_LED, ledState ? HIGH : LOW);
  }
}

// ---- Pagrindinis ciklas ----
void loop() {
  // --- Bluetooth komandos ---
  if (Serial.available()) {
    String cmd = Serial.readStringUntil('\n');
    cmd.trim();
    
    if (cmd == "START") {
      systemEnabled = true;
      Serial.println("OK_START");
    }
    if (cmd == "STOP") {
      systemEnabled = false;
      // Išjungti visus LED ir buzzer
      digitalWrite(GREEN_LED, LOW);
      digitalWrite(YELLOW_LED, LOW);
      digitalWrite(RED_LED, LOW);
      noTone(BUZZER);
      Serial.println("OK_STOP");
    }
  }

  // Sistema išjungta → nieko nedarom
  if (!systemEnabled) {
    delay(50);
    return;
  }

  // --- Matavimas kas 100ms ---
  unsigned long currentTime = millis();
  if (currentTime - lastMeasurement >= MEASUREMENT_INTERVAL) {
    lastMeasurement = currentTime;
    
    float d = getDistance();
    
    // Siunčiame atstumą per Bluetooth
    Serial.print("distance:");
    Serial.println(d, 1);
    
    // Atnaujiname LED + BUZZER logiką
    if (d > 0) {
      updateParkingLogic(d);
    }
  }

  // Valdome buzzer ir LED be delay
  handleBuzzer();
  handleLED();
}
