# OpenShift only. Wraps a folder from scripts/publish.sh, so OpenShift and the VMs run the same build.
#   docker build -f deploy/openshift/Dockerfile --build-arg APP=audit -t audit:0.1.0 artifacts/linux-x64
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
ARG APP
WORKDIR /app
COPY --chmod=755 ${APP}/ ./
RUN set -e; exe=$(basename "$(ls ./*.runtimeconfig.json)" .runtimeconfig.json); ln -s "/app/$exe" /app/start
ENV PLATFORM_CONFIG=/config/settings.json Urls=http://+:8080
EXPOSE 8080
# OpenShift replaces this with a random user id; nothing in the image needs to be writable.
USER 1001
ENTRYPOINT ["/app/start"]
