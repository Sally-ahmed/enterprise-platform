import eslint from '@eslint/js';
import angular from 'angular-eslint';
import sonarjs from 'eslint-plugin-sonarjs';
import tseslint from 'typescript-eslint';

// sonarjs holds the same rules SonarQube applies to TypeScript.
export default tseslint.config({
  files: ['**/*.ts'],
  extends: [eslint.configs.recommended, ...tseslint.configs.recommended, ...angular.configs.tsRecommended, sonarjs.configs.recommended],
  languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
  processor: angular.processInlineTemplates,
  rules: {
    '@angular-eslint/component-class-suffix': 'off',
  },
}, {
  files: ['**/*.html'],
  extends: [...angular.configs.templateRecommended, ...angular.configs.templateAccessibility],
});
