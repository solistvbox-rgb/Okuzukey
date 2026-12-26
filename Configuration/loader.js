define(['baseView', 'loading'], function (BaseView, loading) {
    'use strict';

    // Browsers keep plugin pages after a plugin update: Emby puts only the server version into their
    // URL and answers "not modified" even if the page has changed. So this file and loader.html should
    // stay as they are. They ask the server for the build of the plugin and load the real page
    // (configPage.html and configPage.js) with that build in the URL. If the loader itself ever has to
    // change, give both pages new names in Plugin.GetPages.
    function View(view, params) {
        BaseView.apply(this, arguments);
        var instance = this;
        var mount = view.querySelector('.okuzukeyMount');

        function pageUrl(name, buildId) {
            return ApiClient.getUrl('web/ConfigurationPage', { name: name, b: buildId });
        }

        function loadForm(buildId) {
            return fetch(pageUrl('okuzukeyform', buildId)).then(function (response) {
                if (!response.ok) { throw new Error('HTTP ' + response.status); }
                return response.text();
            });
        }

        function loadScript(buildId) {
            return new Promise(function (resolve, reject) {
                require([pageUrl('okuzukeyformjs', buildId)], resolve, reject);
            });
        }

        loading.show();
        ApiClient.getJSON(ApiClient.getUrl('Okuzukey/Build', { t: Date.now() })).then(function (build) {
            return Promise.all([loadForm(build.Id), loadScript(build.Id)]);
        }).then(function (parts) {
            mount.innerHTML = parts[0];
            instance.settingsForm = parts[1](mount);
        }).catch(function (error) {
            loading.hide();
            mount.textContent = 'The Okuzukey settings could not be loaded (' + ((error && error.message) || 'no answer from the server') + '). Please reload the page.';
        });
    }

    View.prototype = Object.create(BaseView.prototype);
    View.prototype.constructor = View;

    View.prototype.onResume = function () {
        BaseView.prototype.onResume.apply(this, arguments);
        // Not set yet when the page is shown for the first time; the form then loads the settings itself.
        if (this.settingsForm) { this.settingsForm.reload(); }
    };

    return View;
});
