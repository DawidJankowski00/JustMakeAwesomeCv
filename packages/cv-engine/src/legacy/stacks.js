// Imported from CVMaker js/stacks.js (commit c2b6f3d) by scripts/import-cvmaker.mjs — do not edit by hand.
// Copyright (c) 2026 Dawid_Jankowski, MIT licence.
/* eslint-disable */
/* =========================================================
   Built-in tech stack presets.
   `groups` keys are skill categories (translated via I18N "cat.<key>").
   `tech` is the short list inserted into a job / project "Tech stack" field.
   ========================================================= */

  export const stacks = [
    {
      id: "python-fastapi",
      name: "Python · FastAPI",
      groups: {
        lang: ["Python"],
        backend: ["FastAPI", "Pydantic", "SQLAlchemy", "Alembic", "Uvicorn", "Celery", "asyncio"],
        data: ["PostgreSQL", "Redis"],
        testing: ["pytest", "httpx"],
        devops: ["Docker", "GitHub Actions"],
      },
      tech: "Python, FastAPI, Pydantic, SQLAlchemy, PostgreSQL, Docker",
    },
    {
      id: "python-django",
      name: "Python · Django",
      groups: {
        lang: ["Python"],
        backend: ["Django", "Django REST Framework", "Celery", "Gunicorn"],
        data: ["PostgreSQL", "Redis"],
        testing: ["pytest-django", "Factory Boy"],
        devops: ["Docker", "Nginx"],
      },
      tech: "Python, Django, Django REST Framework, Celery, PostgreSQL",
    },
    {
      id: "python-data",
      name: "Python · Data / ML",
      groups: {
        lang: ["Python", "SQL"],
        ml: ["pandas", "NumPy", "scikit-learn", "PyTorch", "Jupyter", "MLflow", "Airflow"],
        data: ["PostgreSQL", "BigQuery"],
        devops: ["Docker", "AWS SageMaker"],
      },
      tech: "Python, pandas, scikit-learn, PyTorch, Airflow",
    },
    {
      id: "dotnet",
      name: ".NET · C#",
      groups: {
        lang: ["C#", "SQL"],
        backend: ["ASP.NET Core", "Web API", "Entity Framework Core", "LINQ", "MediatR", "SignalR", "AutoMapper", "FluentValidation"],
        data: ["MS SQL Server", "PostgreSQL", "Redis"],
        messaging: ["RabbitMQ", "Azure Service Bus"],
        testing: ["xUnit", "NUnit", "Moq"],
        devops: ["Azure", "Azure DevOps", "Docker"],
      },
      tech: "C#, ASP.NET Core, Entity Framework Core, LINQ, MS SQL Server, Azure",
    },
    {
      id: "dotnet-blazor",
      name: ".NET · Blazor",
      groups: {
        lang: ["C#"],
        frontend: ["Blazor", "Razor", "MudBlazor"],
        backend: ["ASP.NET Core", "Entity Framework Core", "LINQ"],
        testing: ["bUnit", "xUnit"],
      },
      tech: "C#, Blazor, ASP.NET Core, Entity Framework Core",
    },
    {
      id: "java-spring",
      name: "Java · Spring Boot",
      groups: {
        lang: ["Java", "SQL"],
        backend: ["Spring Boot", "Spring Data JPA", "Hibernate", "Spring Security", "Spring Cloud", "Maven", "Gradle"],
        data: ["PostgreSQL", "Oracle"],
        messaging: ["Apache Kafka", "RabbitMQ"],
        testing: ["JUnit 5", "Mockito", "Testcontainers"],
        devops: ["Docker", "Kubernetes", "Jenkins"],
      },
      tech: "Java, Spring Boot, Hibernate, Kafka, PostgreSQL, Docker",
    },
    {
      id: "kotlin-backend",
      name: "Kotlin · Ktor / Spring",
      groups: {
        lang: ["Kotlin"],
        backend: ["Ktor", "Spring Boot", "Exposed", "Coroutines"],
        data: ["PostgreSQL"],
        testing: ["Kotest", "MockK"],
      },
      tech: "Kotlin, Spring Boot, Coroutines, PostgreSQL",
    },
    {
      id: "node",
      name: "Node.js · TypeScript",
      groups: {
        lang: ["TypeScript", "JavaScript"],
        backend: ["Node.js", "NestJS", "Express", "Prisma", "TypeORM", "GraphQL", "REST"],
        data: ["PostgreSQL", "MongoDB", "Redis"],
        testing: ["Jest", "Supertest"],
        devops: ["Docker", "AWS Lambda"],
      },
      tech: "TypeScript, Node.js, NestJS, Prisma, PostgreSQL",
    },
    {
      id: "react",
      name: "React · Next.js",
      groups: {
        lang: ["TypeScript", "JavaScript"],
        frontend: ["React", "Next.js", "Redux Toolkit", "TanStack Query", "Tailwind CSS", "Vite", "HTML5", "CSS3"],
        testing: ["Jest", "React Testing Library", "Playwright"],
        tools: ["Storybook", "Figma"],
      },
      tech: "TypeScript, React, Next.js, Redux Toolkit, Tailwind CSS",
    },
    {
      id: "angular",
      name: "Angular",
      groups: {
        lang: ["TypeScript"],
        frontend: ["Angular", "RxJS", "NgRx", "Angular Material", "SCSS"],
        testing: ["Jasmine", "Karma", "Cypress"],
        tools: ["Nx", "Storybook"],
      },
      tech: "TypeScript, Angular, RxJS, NgRx, Angular Material",
    },
    {
      id: "vue",
      name: "Vue · Nuxt",
      groups: {
        lang: ["TypeScript", "JavaScript"],
        frontend: ["Vue 3", "Nuxt", "Pinia", "Vite", "Tailwind CSS"],
        testing: ["Vitest", "Cypress"],
      },
      tech: "TypeScript, Vue 3, Nuxt, Pinia, Vite",
    },
    {
      id: "go",
      name: "Go",
      groups: {
        lang: ["Go", "SQL"],
        backend: ["Gin", "Echo", "gRPC", "Protobuf", "GORM"],
        data: ["PostgreSQL", "Redis"],
        messaging: ["NATS", "Apache Kafka"],
        devops: ["Docker", "Kubernetes", "Prometheus"],
      },
      tech: "Go, gRPC, Gin, PostgreSQL, Kubernetes",
    },
    {
      id: "rust",
      name: "Rust",
      groups: {
        lang: ["Rust"],
        backend: ["Tokio", "Axum", "Actix Web", "Serde", "SQLx"],
        data: ["PostgreSQL"],
        tools: ["Cargo", "Clippy"],
      },
      tech: "Rust, Tokio, Axum, Serde, SQLx",
    },
    {
      id: "php-laravel",
      name: "PHP · Laravel",
      groups: {
        lang: ["PHP 8", "JavaScript"],
        backend: ["Laravel", "Eloquent ORM", "Livewire", "Composer"],
        frontend: ["Vue.js", "Inertia.js"],
        data: ["MySQL", "Redis"],
        testing: ["PHPUnit", "Pest"],
      },
      tech: "PHP, Laravel, Eloquent ORM, MySQL, Redis",
    },
    {
      id: "php-symfony",
      name: "PHP · Symfony",
      groups: {
        lang: ["PHP 8"],
        backend: ["Symfony", "Doctrine ORM", "API Platform", "Twig"],
        data: ["MySQL", "PostgreSQL"],
        testing: ["PHPUnit", "Behat"],
      },
      tech: "PHP, Symfony, Doctrine ORM, API Platform, MySQL",
    },
    {
      id: "ruby-rails",
      name: "Ruby on Rails",
      groups: {
        lang: ["Ruby"],
        backend: ["Ruby on Rails", "ActiveRecord", "Sidekiq", "Hotwire"],
        data: ["PostgreSQL", "Redis"],
        testing: ["RSpec", "Capybara"],
      },
      tech: "Ruby, Rails, ActiveRecord, Sidekiq, PostgreSQL",
    },
    {
      id: "flutter",
      name: "Flutter",
      groups: {
        lang: ["Dart"],
        mobile: ["Flutter", "Bloc", "Riverpod", "Dio"],
        backend: ["Firebase"],
        testing: ["flutter_test", "Mockito"],
      },
      tech: "Dart, Flutter, Bloc, Firebase",
    },
    {
      id: "android",
      name: "Android · Kotlin",
      groups: {
        lang: ["Kotlin", "Java"],
        mobile: ["Jetpack Compose", "Coroutines", "Flow", "Room", "Retrofit", "Hilt", "MVVM"],
        testing: ["JUnit", "Espresso"],
        tools: ["Android Studio", "Gradle"],
      },
      tech: "Kotlin, Jetpack Compose, Coroutines, Room, Retrofit",
    },
    {
      id: "ios",
      name: "iOS · Swift",
      groups: {
        lang: ["Swift"],
        mobile: ["SwiftUI", "UIKit", "Combine", "Core Data", "Swift Concurrency"],
        testing: ["XCTest"],
        tools: ["Xcode", "Fastlane"],
      },
      tech: "Swift, SwiftUI, Combine, Core Data",
    },
    {
      id: "react-native",
      name: "React Native",
      groups: {
        lang: ["TypeScript"],
        mobile: ["React Native", "Expo", "React Navigation", "Redux Toolkit"],
        testing: ["Jest", "Detox"],
      },
      tech: "TypeScript, React Native, Expo, Redux Toolkit",
    },
    {
      id: "devops",
      name: "DevOps · Cloud",
      groups: {
        lang: ["Bash", "Python", "YAML"],
        devops: ["AWS", "Azure", "Terraform", "Kubernetes", "Helm", "Docker", "GitHub Actions", "GitLab CI", "Argo CD", "Ansible"],
        tools: ["Prometheus", "Grafana", "ELK Stack"],
      },
      tech: "AWS, Terraform, Kubernetes, Helm, GitHub Actions",
    },
    {
      id: "data-eng",
      name: "Data Engineering",
      groups: {
        lang: ["SQL", "Python", "Scala"],
        ml: ["Apache Spark", "Apache Airflow", "dbt", "Databricks"],
        data: ["Snowflake", "BigQuery", "PostgreSQL"],
        messaging: ["Apache Kafka"],
      },
      tech: "Python, Spark, Airflow, dbt, Snowflake",
    },
    {
      id: "qa",
      name: "QA Automation",
      groups: {
        lang: ["TypeScript", "Java", "Python"],
        testing: ["Playwright", "Cypress", "Selenium WebDriver", "Postman", "REST Assured", "JMeter", "Cucumber"],
        tools: ["Jira", "TestRail", "Allure"],
      },
      tech: "Playwright, Cypress, Selenium, Postman",
    },
    {
      id: "cpp",
      name: "C++",
      groups: {
        lang: ["C++17/20", "C"],
        backend: ["STL", "Boost", "Qt", "CMake"],
        testing: ["GoogleTest"],
        tools: ["GDB", "Valgrind", "Linux"],
      },
      tech: "C++20, STL, Boost, CMake, Qt",
    },
  ];
