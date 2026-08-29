using System;
using GTA;
using GTA.Native;

public class GTA4StyleCarExit : Script
{
    // Настройки
    private const int PRESERVE_TICKS_AFTER_EXIT = 3600; // сколько тиков после выхода удерживать угол
    private const float VEHICLE_MOVE_THRESHOLD = 0.5f;  // скорость (м/с); если машина выше этой скорости — перестаём удерживать
    private const int ExitHoldThreshold = 20; // тиков для распознавания долгого удержания (~0.33s при 60 FPS)

    // Состояние сохранения угла
    private Vehicle _lastVehicle = null;
    private float _savedSteeringAngle = 0.0f;
    private bool _preserveActive = false;
    private int _preserveCounter = 0;

    // Состояние кнопки и намерений игрока
    private int _exitHoldCounter = 0;
    private bool _playerRequestedEngineOff = false;

    // Для детекции входа/выхода и отслеживания руля
    private bool _wasInVehicle = false;
    private float _lastObservedSteering = 0.0f;

    public GTA4StyleCarExit()
    {
        Tick += OnTick;
        Interval = 0;
        try { Game.ToggleSteeringAutoCenteringWhenExitingVehicle(false); } catch { }
    }

    private void OnTick(object sender, EventArgs e)
    {
        Ped player = Game.Player.Character;
        if (player == null || !player.Exists()) return;

        Vehicle currentVeh = player.CurrentVehicle;
        bool isInVehicle = currentVeh != null && currentVeh.Exists();

        // --- Обработка перехода: вход в машину ---
        if (isInVehicle && !_wasInVehicle)
        {
            _preserveActive = false;
            _preserveCounter = 0;
            _playerRequestedEngineOff = false;

            try { _lastObservedSteering = currentVeh.SteeringAngle; } catch { _lastObservedSteering = 0.0f; }
            _lastVehicle = currentVeh;
        }

        // --- Обработка удержания кнопки Exit ---
        bool isExitPressedNow = false;
        try { isExitPressedNow = Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)Control.VehicleExit); } catch { isExitPressedNow = false; }

        if (isExitPressedNow)
        {
            _exitHoldCounter++;
            if (_exitHoldCounter >= ExitHoldThreshold && !_playerRequestedEngineOff)
            {
                _playerRequestedEngineOff = true;
            }
        }
        else
        {
            _exitHoldCounter = 0;
        }

        // --- Обработка короткого нажатия (just pressed) ---
        bool exitJustPressed = false;
        try { exitJustPressed = Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, (int)Control.VehicleExit); } catch { exitJustPressed = false; }

        if (isInVehicle)
        {
            // Если короткое нажатие — сохраняем угол и активируем preserve для выхода
            if (exitJustPressed)
            {
                if (_playerRequestedEngineOff)
                {
                    _playerRequestedEngineOff = false;
                }

                try
                {
                    _savedSteeringAngle = currentVeh.SteeringAngle;
                    _lastVehicle = currentVeh;
                    _preserveActive = true;
                    _preserveCounter = PRESERVE_TICKS_AFTER_EXIT;
                }
                catch (Exception ex) { }

                // При коротком нажатии — принудительно держим двигатель включённым (если игрок не держал кнопку долго)
                if (!_playerRequestedEngineOff)
                {
                    try { Function.Call(Hash.SET_VEHICLE_ENGINE_ON, currentVeh.Handle, true, true, true); }
                    catch (Exception ex) { }
                }
            }

            // Если игрок в машине и машина движется (мы считаем, что он управляет) — постоянно обновляем savedAngle,
            // НО только если preserve НЕ активен! Если preserve активен, мы не должны обновлять угол, чтобы не сбросить сохранённое значение.
            if (currentVeh != null && currentVeh.Exists())
            {
                bool driving = false;
                try { driving = currentVeh.Speed > VEHICLE_MOVE_THRESHOLD; } catch { driving = false; }

                float currentAngle = SafeGetSteeringAngle(currentVeh);

                // Обновляем сохранённый угол только если preserve не активен
                if (!_preserveActive && (driving || Math.Abs(currentAngle - _lastObservedSteering) > 2.0f))
                {
                    _savedSteeringAngle = currentAngle;
                    _lastObservedSteering = currentAngle;
                    _preserveActive = false;
                    _preserveCounter = 0;
                }
            }

            // Если preserve активен и это та самая машина — продолжаем применять угол и (если нужно) держать двигатель
            if (_preserveActive && _lastVehicle != null && _lastVehicle.Exists() && currentVeh.Handle == _lastVehicle.Handle)
            {
                TryApplySavedAngle(_lastVehicle);

                if (!_playerRequestedEngineOff)
                {
                    try { Function.Call(Hash.SET_VEHICLE_ENGINE_ON, _lastVehicle.Handle, true, true, true); }
                    catch (Exception ex) { }
                }
            }
        }
        else
        {
            // Игрок вне машины
            if (_preserveActive && _lastVehicle != null && _lastVehicle.Exists())
            {
                // Если машина поехала (кто-то тронул её) — прекращаем удержание и сбрасываем намерение выключения (т.к. ситуация изменилась)
                bool moving = false;
                try { moving = _lastVehicle.Speed > VEHICLE_MOVE_THRESHOLD; } catch { moving = false; }

                if (moving)
                {
                    _preserveActive = false;
                    _preserveCounter = 0;
                    _playerRequestedEngineOff = false;
                    _lastVehicle = null;
                    _wasInVehicle = false;
                    return;
                }

                TryApplySavedAngle(_lastVehicle);

                // Не включаем двигатель, если игрок ранее долгим удержанием пометил выключение
                if (!_playerRequestedEngineOff)
                {
                    try { Function.Call(Hash.SET_VEHICLE_ENGINE_ON, _lastVehicle.Handle, true, true, true); }
                    catch (Exception ex) { }
                }

                _preserveCounter--;
                if (_preserveCounter <= 0)
                {
                    _preserveActive = false;
                    _lastVehicle = null;
                }
            }
            else
            {
                // Если вне машины и preserve не активен, но _lastVehicle ещё жив — сбрасываем
                if (_lastVehicle != null)
                {
                    _lastVehicle = null;
                }
            }
        }

        // Обновляем флаг wasInVehicle для следующего тика
        _wasInVehicle = isInVehicle;
    }

    private void TryApplySavedAngle(Vehicle veh)
    {
        if (veh == null || !veh.Exists()) return;
        try { veh.SteeringAngle = _savedSteeringAngle; } catch (Exception ex) { }
    }

    private float SafeGetSteeringAngle(Vehicle veh)
    {
        if (veh == null || !veh.Exists()) return 0.0f;
        try { return veh.SteeringAngle; } catch { return 0.0f; }
    }
}