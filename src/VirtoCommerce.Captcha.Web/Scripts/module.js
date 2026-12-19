// Call this to register your module to main application
var moduleName = 'VirtoCommerce.Captcha';

if (AppDependencies !== undefined) {
    AppDependencies.push(moduleName);
}

angular.module(moduleName, [])
    .config(['$stateProvider',
        function ($stateProvider) {
            $stateProvider
                .state('workspace.CaptchaState', {
                    url: '/captcha',
                    templateUrl: '$(Platform)/Scripts/common/templates/home.tpl.html',
                    controller: [
                        'platformWebApp.bladeNavigationService',
                        function (bladeNavigationService) {
                            var newBlade = {
                                id: 'blade1',
                                controller: 'VirtoCommerce.Captcha.helloWorldController',
                                template: 'Modules/$(VirtoCommerce.Captcha)/Scripts/blades/hello-world.html',
                                isClosingDisabled: true,
                            };
                            bladeNavigationService.showBlade(newBlade);
                        }
                    ]
                });
        }
    ])
    .run(['platformWebApp.mainMenuService', '$state',
        function (mainMenuService, $state) {
            //Register module in main menu
            var menuItem = {
                path: 'browse/captcha',
                icon: 'fa fa-cube',
                title: 'Captcha',
                priority: 100,
                action: function () { $state.go('workspace.CaptchaState'); },
                permission: 'captcha:access',
            };
            mainMenuService.addMenuItem(menuItem);
        }
    ]);
