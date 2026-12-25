# The whole image: one file, on top of nothing.
#
#   dotnet publish -r linux-x64 -o out
#   docker build -t postcard .
#   docker run --rm -p 8080:8080 postcard
#
# FROM scratch is an empty file system: no shell, no C library, no certificates, no /etc/passwd.
# That is why the user is a number; 65534 is the one that owns nothing.
FROM scratch
COPY out/postcard /postcard
USER 65534:65534
EXPOSE 8080
ENTRYPOINT ["/postcard"]
