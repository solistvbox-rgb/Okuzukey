define(['loading', 'emby-input', 'emby-button', 'emby-checkbox', 'emby-select'], function (loading) {
    'use strict';

    var pluginUniqueId = '8f3b6a2e-8e1d-4a2b-9c3a-1f7e6d5c4b3a';

    // Called by loader.js once the form is on the page.
    return function SettingsForm(page) {
        function byId(id) { return page.querySelector('#' + id); }

        function populateForm(config) {
            byId('EnableKomga').checked = config.EnableKomga;
            byId('KomgaBaseUrl').value = config.KomgaBaseUrl || '';
            byId('KomgaTimeoutSeconds').value = config.KomgaTimeoutSeconds || 30;
            byId('KomgaMaxConcurrentRequests').value = config.KomgaMaxConcurrentRequests || 4;
            byId('KomgaLibraryPathOnEmby').value = config.KomgaLibraryPathOnEmby || '';
            byId('KomgaLibraryPathOnKomga').value = config.KomgaLibraryPathOnKomga || '';
            byId('LoggingLevel').value = config.LoggingLevel || 'Normal';

            // The saved API key is never put into the field, not even encrypted.
            byId('KomgaApiKey').value = '';
            byId('KomgaApiKey').disabled = false;
            byId('RemoveKomgaApiKey').checked = false;
        }

        function showKeyStatus(status) {
            var statusEl = byId('KomgaKeyStatus');
            statusEl.style.color = status.IsUnreadable ? '#e5484d' : '';
            statusEl.textContent = status.IsUnreadable
                ? 'The saved API key can no longer be decrypted. Please enter it again.'
                : (status.IsSaved ? 'An API key is saved. Leave the field empty to keep it.' : 'No API key saved.');
            byId('RemoveKomgaApiKeyContainer').style.display = status.IsSaved ? '' : 'none';
        }

        // Emby's ApiClient rejects with the response; its body is the reason, e.g. from Plugin.UpdateConfiguration.
        function showError(error, prefix) {
            var fallback = 'No answer from the Emby server.';
            var read = error && typeof error.text === 'function' ? error.text() : Promise.resolve(error && error.message);
            return read.catch(function () { return fallback; }).then(function (text) {
                loading.hide();
                byId('SaveResult').textContent = '✗ ' + prefix + (text || fallback);
            });
        }

        function applyFormToConfig(config) {
            config.EnableKomga = byId('EnableKomga').checked;
            config.KomgaBaseUrl = byId('KomgaBaseUrl').value;
            config.KomgaApiKey = byId('KomgaApiKey').value; // empty: the server keeps the saved key
            config.RemoveKomgaApiKey = byId('RemoveKomgaApiKey').checked;

            var timeoutValue = Number.parseInt(byId('KomgaTimeoutSeconds').value, 10);
            config.KomgaTimeoutSeconds = Number.isNaN(timeoutValue) || timeoutValue <= 0 ? 30 : Math.min(timeoutValue, 300);

            var concurrencyValue = Number.parseInt(byId('KomgaMaxConcurrentRequests').value, 10);
            config.KomgaMaxConcurrentRequests = Number.isNaN(concurrencyValue) || concurrencyValue < 1 || concurrencyValue > 20 ? 4 : concurrencyValue;

            config.KomgaLibraryPathOnEmby = byId('KomgaLibraryPathOnEmby').value;
            config.KomgaLibraryPathOnKomga = byId('KomgaLibraryPathOnKomga').value;
            config.LoggingLevel = byId('LoggingLevel').value;

            return config;
        }

        function loadConfig() {
            loading.show();
            byId('SaveResult').textContent = '';
            Promise.all([
                ApiClient.getPluginConfiguration(pluginUniqueId),
                ApiClient.getJSON(ApiClient.getUrl('Okuzukey/KomgaKeyStatus', { t: Date.now() }))
            ]).then(function (results) {
                populateForm(results[0]);
                showKeyStatus(results[1]);
                loading.hide();
            }).catch(function (error) {
                showError(error, 'The settings could not be loaded: ');
            });
        }

        byId('RemoveKomgaApiKey').addEventListener('change', function () {
            var field = byId('KomgaApiKey');
            field.disabled = this.checked;
            if (this.checked) { field.value = ''; }
        });

        page.querySelector('#btnTestKomga').addEventListener('click', function () {
            var resultEl = byId('KomgaTestResult');
            var timeoutValue = Number.parseInt(byId('KomgaTimeoutSeconds').value, 10);

            resultEl.style.color = '';
            resultEl.textContent = 'Testing...';
            loading.show();

            ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('Okuzukey/KomgaTest'),
                data: JSON.stringify({
                    BaseUrl: byId('KomgaBaseUrl').value,
                    ApiKey: byId('KomgaApiKey').value,
                    TimeoutSeconds: Number.isNaN(timeoutValue) ? 0 : timeoutValue
                }),
                contentType: 'application/json',
                dataType: 'json'
            }).then(function (result) {
                loading.hide();
                resultEl.style.color = result.Success ? '#52b54b' : '#e5484d';
                resultEl.textContent = (result.Success ? '✓ ' : '✗ ') + result.Message;
            }, function () {
                loading.hide();
                resultEl.style.color = '#e5484d';
                resultEl.textContent = '✗ The test request to the Emby server failed (are you signed in as an administrator?).';
            });
        });

        page.querySelector('.okuzukeyConfigForm').addEventListener('submit', function (e) {
            e.preventDefault();

            // Without the scheme every single Komga request would fail.
            var urlField = byId('KomgaBaseUrl');
            var url = urlField.value.trim();
            if (byId('EnableKomga').checked && url && !/^https?:\/\/[^\/\s]+/i.test(url)) {
                var messageEl = byId('KomgaTestResult');
                messageEl.style.color = '#e5484d';
                messageEl.textContent = '✗ Not saved: the Komga server URL must start with http:// or https://, e.g. http://192.168.1.10:25600';
                urlField.focus();
                return false;
            }

            loading.show();
            byId('SaveResult').textContent = '';

            ApiClient.getPluginConfiguration(pluginUniqueId).then(function (config) {
                applyFormToConfig(config);
                ApiClient.updatePluginConfiguration(pluginUniqueId, config).then(function (result) {
                    Dashboard.processPluginConfigurationUpdateResult(result);
                    loadConfig();
                }, function (error) {
                    showError(error, '');
                });
            }, function (error) {
                showError(error, 'The settings were not saved: ');
            });

            return false;
        });

        loadConfig();

        return { reload: loadConfig };
    };
});
