output "sns_topic_arn" {
    description = "ARN that receives alarm and recovery notifications."
    value       = aws_sns_topic.alarms.arn
}

output "sns_topic_name" {
    description = "Name of the alarm notification topic."
    value       = aws_sns_topic.alarms.name
}
